using System.Text.Json;
using Apg.Core.Alerts;
using Apg.Core.Geometry;
using Apg.Core.Parking;
using Apg.Core.Replay;
using Apg.Core.Tracking;
using Apg.Vision.Detection;
using Apg.Vision.Imaging;
using Apg.Vision.Reid;

namespace Apg.Vision.Pipeline;

/// <summary>
/// Cấu hình một camera cho apg-vision: khối layout như tools/Replay (mét) cộng hiệu chỉnh 4 điểm mặt đất.
/// <c>calibration.image_points</c> theo thứ tự gần-trái, gần-phải, xa-phải, xa-trái, toạ độ chuẩn hóa 0..1 hoặc pixel
/// (khi có <c>calibration.image_size</c>), cùng <c>width_m</c> (cạnh 1→2) và <c>depth_m</c> (cạnh 2→3).
/// Hoặc <c>homography</c>: 9 số, ảnh chuẩn hóa → mặt đất.
/// </summary>
/// <param name="PrivacyMasks">Vùng <c>privacy_masks</c>: đa giác toạ độ chuẩn hóa 0..1, tô đen trước AI và trong clip.</param>
public sealed record VisionLayout(CameraLayout Camera, Homography ImageToGround, bool Armed, bool StaffMode, double? ReprojErrorM,
    IReadOnlyList<IReadOnlyList<Pt>>? PrivacyMasks = null)
{
    public static VisionLayout Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var e = doc.RootElement;
        var cam = ScenarioRunner.ParseLayout(e);
        Homography h;
        double? err = null;
        if (e.TryGetProperty("homography", out var hm))
        {
            h = Homography.FromMatrix([.. hm.EnumerateArray().Select(x => x.GetDouble())]);
        }
        else
        {
            var c = e.GetProperty("calibration");
            double sw = 1, sh = 1;
            if (c.TryGetProperty("image_size", out var sz))
            {
                sw = sz[0].GetDouble();
                sh = sz[1].GetDouble();
            }

            var pts = c.GetProperty("image_points").EnumerateArray().Select(p => new Pt(p[0].GetDouble() / sw, p[1].GetDouble() / sh)).ToList();
            var r = Calibration.Compute(pts, c.GetProperty("width_m").GetDouble(), c.GetProperty("depth_m").GetDouble());
            h = r.ImageToGround;
            err = r.ReprojErrorM;
        }

        IReadOnlyList<IReadOnlyList<Pt>> masks = e.TryGetProperty("privacy_masks", out var pm)
            ? [.. pm.EnumerateArray().Select(poly => (IReadOnlyList<Pt>)[.. poly.EnumerateArray().Select(p => new Pt(p[0].GetDouble(), p[1].GetDouble()))])]
            : [];
        return new VisionLayout(cam, h,
            e.TryGetProperty("armed", out var a) && a.GetBoolean(),
            e.TryGetProperty("staff_mode", out var s) && s.GetBoolean(), err, masks);
    }
}

/// <summary>Một dòng sự kiện đầu ra (ghi events.jsonl và in ra màn hình).</summary>
public sealed record VisionEvent(double At, string Type, string Text, object? Data = null);

/// <summary>
/// Chuỗi MVP-1 cho một camera bãi xe (docs/tech/03): detection → ByteTrack (xe và người tách riêng) → footprint qua homography
/// → lọc kích thước thật → <see cref="ParkingPipeline"/> → <see cref="DepartureAlertBridge"/> → <see cref="AlertManager"/>.
/// Gán chủ xe (TUY-120): <see cref="OwnerAssociator"/> chọn 0–2 chủ cho mỗi vé, embedding OSNet của chủ giữ trong RAM; khi xe
/// đang bị đưa đi, so người đi cạnh xe với chủ và gửi <see cref="TakerHint"/> cho pipeline. Không an toàn đa luồng.
/// </summary>
public sealed class VisionPipeline
{
    private const int CocoPerson = 0;

    private readonly VisionLayout _layout;
    private readonly ByteTracker _vehTracker;
    private readonly ByteTracker _perTracker;
    private readonly OsnetEmbedder? _reid;
    private readonly AlertManager _alerts;
    private readonly Dictionary<string, Queue<(double T, Pt P)>> _hist = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (TrackOut Box, Pt Ground, double T)> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<float[]>> _ownerEmb = new(StringComparer.Ordinal); // ticket → embeddings
    private readonly Dictionary<string, string> _vehTicket = new(StringComparer.Ordinal); // track xe → ticket
    private readonly Dictionary<string, double> _lastHint = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TakerHint> _hints = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double M, Pt Last)> _walked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _alive = new(StringComparer.Ordinal);
    private readonly List<string> _replay = [];
    private readonly OwnerAssociator _assoc = new();
    private readonly Dictionary<string, List<(double T, BgrImage Crop, double Quality)>> _personCrops = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BgrImage> _takerCrop = new(StringComparer.Ordinal); // track xe → crop người dắt gần nhất
    private readonly HashSet<string> _arrivalSent = new(StringComparer.Ordinal);
    private Dictionary<string, List<float[]>> _staff = new(StringComparer.Ordinal); // nhân viên đang trong ca → embedding ảnh ngoại hình
    private int _lastTick = -1;
    private int _ids;

    public VisionPipeline(VisionLayout layout, double fps, OsnetEmbedder? reid, DateTimeOffset origin, Func<string, string>? newId = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _reid = reid;
        Origin = origin;
        // track_buffer = 3 s × fps (docs/tech/03 mục 3.2); ByteTracker tính BufferFrames = fps/30 × trackBuffer.
        _vehTracker = new ByteTracker(fps, 90) { TrackThresh = 0.45, MatchThresh = 0.8 };
        _perTracker = new ByteTracker(fps, 90) { TrackThresh = 0.45, MatchThresh = 0.8 };
        Parking = new ParkingPipeline(layout.Camera, newId ?? (p => $"{p}{++_ids}")) { Armed = layout.Armed, StaffMode = layout.StaffMode };
        _alerts = new AlertManager(() => $"alt{++_ids}");
    }

    public DateTimeOffset Origin { get; }

    public ParkingPipeline Parking { get; }

    /// <summary>Lớp COCO coi là xe ở bãi: xe đạp 1, xe máy 3 (ô tô 2 bật bằng <see cref="IncludeCars"/>).</summary>
    public bool IncludeCars { get; init; }

    /// <summary>Lọc theo kích thước thật: bề ngang footprint xe 0,5–2,3 m (docs/tech/03 mục 3.3).</summary>
    public bool SizeFilter { get; init; } = true;

    /// <summary>Đầu ra replay (.jsonl như tools/Replay): appear/move/disappear theo track thật.</summary>
    public IReadOnlyList<string> ReplayLines => _replay;

    public int VehicleTracksSeen { get; private set; }

    public int PersonTracksSeen { get; private set; }

    public int SizeRejected { get; private set; }

    /// <summary>Số vé còn giữ embedding chủ xe trong RAM (TUY-127: xóa khi phiếu đóng, không bao giờ ghi ra đĩa).</summary>
    public int OwnerEmbeddingTickets => _ownerEmb.Count;

    /// <summary>Mỗi đầu ra của <see cref="ParkingPipeline"/> (chế độ <c>serve</c> chuyển nguyên cho apg-edge).</summary>
    public Action<PipelineOutput>? OnOutput { get; init; }

    /// <summary>
    /// Ảnh cho thẻ cảnh báo và danh sách xe (TUY-124): (kind, owner id, ảnh). kind: arrival_vehicle, arrival_person (owner = vé),
    /// taker, snapshot (owner = lượt rời). Khung đã che vùng riêng tư từ trước.
    /// </summary>
    public Action<string, string, BgrImage>? OnImage { get; init; }

    /// <summary>Độ giống tối thiểu với ảnh ngoại hình nhân viên để coi người dắt xe là nhân viên (TUY-123, cần chỉnh trên dữ liệu pilot).</summary>
    public double StaffSimThreshold { get; init; } = 0.65;

    /// <summary>Số nhân viên đang trong ca có ảnh ngoại hình.</summary>
    public int StaffCount => _staff.Count;

    /// <summary>Thay bộ embedding nhân viên đang trong ca (apg-edge gửi khi đổi ca/ảnh). Chỉ giữ trong RAM.</summary>
    public void SetStaffGallery(IReadOnlyDictionary<string, List<float[]>> staff) =>
        _staff = staff is null ? new(StringComparer.Ordinal) : new Dictionary<string, List<float[]>>(staff, StringComparer.Ordinal);

    /// <summary>Chiều cao tối thiểu của crop người để lấy embedding chủ xe (thiết kế ghi 96 px; sub stream 640×360 thường nhỏ hơn).</summary>
    public int OwnerCropMinH { get; init; } = 64;

    /// <summary>Phương sai Laplacian tối thiểu (ảnh xám 64 px cao) để coi crop là không mờ.</summary>
    public double OwnerCropMinSharpness { get; init; } = 20;

    public int OwnerCropsPerPerson { get; init; } = 5;

    /// <summary>Bộ gán chủ (tham số chỉnh được: bán kính, cửa sổ, ngưỡng). Mặc định theo docs/tech/03 mục 3.5.</summary>
    public OwnerAssociator Owners => _assoc;

    /// <summary>Tự chạy AlertManager riêng (CLI <c>run</c>). Dưới apg-edge thì tắt: cảnh báo do apg-edge quyết định.</summary>
    public bool LocalAlerts { get; init; } = true;

    public IReadOnlyList<VisionEvent> OnFrame(double t, BgrImage frame, IReadOnlyList<Det> dets)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(dets);
        var now = Origin.AddSeconds(t);
        var vehClasses = IncludeCars ? new HashSet<int> { 1, 2, 3 } : [1, 3];
        var vDets = dets.Where(d => vehClasses.Contains(d.ClassId)).Select(d => new Apg.Core.Tracking.Detection(d.X1, d.Y1, d.X2, d.Y2, d.Score, d.ClassId)).ToList();
        var pDets = dets.Where(d => d.ClassId == CocoPerson).Select(d => new Apg.Core.Tracking.Detection(d.X1, d.Y1, d.X2, d.Y2, d.Score, d.ClassId)).ToList();
        var tracks = new List<GroundTrack>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (prefix, kind, outs) in new[] { ("v", "vehicle", _vehTracker.Update(vDets)), ("p", "person", _perTracker.Update(pDets)) })
        {
            foreach (var o in outs.Where(o => o.Activated))
            {
                var id = $"{prefix}{o.TrackId}";
                var g = Ground(frame, (o.X1 + o.X2) / 2, o.Y2);
                if (g is null)
                {
                    continue;
                }

                if (kind is "vehicle" && SizeFilter)
                {
                    var l = Ground(frame, o.X1, o.Y2);
                    var r = Ground(frame, o.X2, o.Y2);
                    var w = l is null || r is null ? 0 : Dist(l.Value, r.Value);
                    if (w is < 0.5 or > 2.3)
                    {
                        SizeRejected++;
                        continue;
                    }
                }

                seen.Add(id);
                tracks.Add(new GroundTrack(id, kind, g.Value, Speed(id, t, g.Value)));
                _last[id] = (o, g.Value, t);
                Replay(t, id, kind, g.Value);
            }
        }

        foreach (var gone in _alive.Where(a => !seen.Contains(a)).ToList())
        {
            _alive.Remove(gone);
            _replay.Add(Json(new { at = Math.Round(t, 2), type = "disappear", track = gone }));
        }

        var events = new List<VisionEvent>();
        UpdateTakerHints(t, frame, tracks);
        Handle(t, now, Parking.OnFrame(now, tracks), tracks, events, frame);
        if ((int)t != _lastTick)
        {
            _lastTick = (int)t;
            Handle(t, now, Parking.Tick(now), tracks, events, frame);
        }

        CollectOwners(t, frame, tracks, events);

        return events;
    }

    /// <summary>
    /// Khung lúc nhàn (không chạy detector): chỉ cho đồng hồ của ô/vé chạy, không đưa track rỗng vào pipeline
    /// (track rỗng sẽ làm ô "trống" giả).
    /// </summary>
    public IReadOnlyList<VisionEvent> Idle(double t)
    {
        var events = new List<VisionEvent>();
        if ((int)t != _lastTick)
        {
            _lastTick = (int)t;
            Handle(t, Origin.AddSeconds(t), Parking.Tick(Origin.AddSeconds(t)), [], events);
        }

        ResolveOwners(t, events);
        return events;
    }

    /// <summary>Chạy tiếp vài chục giây không có khung để máy trạng thái ô/vé hết hạn (cuối clip).</summary>
    public IReadOnlyList<VisionEvent> Drain(double fromT, double seconds)
    {
        var events = new List<VisionEvent>();
        for (var t = fromT; t <= fromT + seconds; t += 1)
        {
            Handle(t, Origin.AddSeconds(t), Parking.Tick(Origin.AddSeconds(t)), [], events);
        }

        ResolveOwners(fromT + seconds, events);
        return events;
    }

    private void Handle(double t, DateTimeOffset now, IReadOnlyList<PipelineOutput> outs, List<GroundTrack> tracks, List<VisionEvent> events, BgrImage? frame = null)
    {
        foreach (var o in outs)
        {
            OnOutput?.Invoke(o);
            switch (o)
            {
                case SlotChanged sc:
                    events.Add(new VisionEvent(t, "slot", $"ô {sc.Change.SlotId}: {sc.Change.From} → {sc.Change.To}", sc.Change));
                    break;
                case TicketChanged { Change: TicketOpened op }:
                    events.Add(new VisionEvent(t, "ticket_opened", $"mở phiếu {op.Ticket.DisplayNo:000} ở ô {op.Ticket.SlotId}", op.Ticket));
                    OnTicketOpened(t, op.Ticket, tracks, frame);
                    break;
                case TicketChanged { Change: TicketUpdated up }:
                    events.Add(new VisionEvent(t, "ticket_updated", $"phiếu {up.Ticket.DisplayNo:000}: {up.Ticket.State}", up.Ticket));
                    break;
                case TicketChanged { Change: TicketClosed cl }:
                    events.Add(new VisionEvent(t, "ticket_closed", $"đóng phiếu {cl.Ticket.DisplayNo:000} ({cl.Ticket.CloseReason})", cl.Ticket));
                    _ownerEmb.Remove(cl.Ticket.Id);
                    _arrivalSent.Remove(cl.Ticket.Id);
                    _assoc.OnTicketClosed(cl.Ticket.Id);
                    break;
                case DoorExited dx:
                    events.Add(new VisionEvent(t, "door_exit", $"có người ra cửa ({dx.Exit.Source})", dx.Exit));
                    break;
                case DepartureScored ds:
                    // Ảnh cho thẻ cảnh báo (TUY-124): người đang dắt xe và toàn cảnh lúc xe ra.
                    if (OnImage is not null)
                    {
                        if (_takerCrop.TryGetValue(ds.Departure.TrackId, out var tc))
                        {
                            OnImage("taker", ds.DepartureId, tc);
                        }

                        if (frame is not null)
                        {
                            OnImage("snapshot", ds.DepartureId, frame);
                        }
                    }

                    _takerCrop.Remove(ds.Departure.TrackId);

                    var key = ds.Score.Decision.ToString().ToLowerInvariant();
                    events.Add(new VisionEvent(t, "departure", $"xe phiếu {ds.Ticket.DisplayNo:000} rời đi: điểm {ds.Score.Score:0.00} → {key} [{string.Join(", ", ds.Score.Reasons.Select(r => $"{r.Code} {r.Delta:+0.00;-0.00}"))}]",
                        new { ds.DepartureId, ds.Departure, ds.Features, ds.Score }));
                    if (LocalAlerts && DepartureAlertBridge.ToAlert(ds.DepartureId, ds.Ticket, ds.Score, _layout.Camera.CameraId, shadow: false) is { } req)
                    {
                        foreach (var e in _alerts.Raise(req, now))
                        {
                            if (e is AlertCreated ac)
                            {
                                events.Add(new VisionEvent(t, "alert", $"CẢNH BÁO {ac.Alert.Level}: {ac.Alert.Title}", ac.Alert));
                            }
                        }
                    }

                    break;
            }
        }
    }

    private void OnTicketOpened(double t, Ticket ticket, List<GroundTrack> tracks, BgrImage? frame)
    {
        var veh = tracks.Where(x => x.Kind is "vehicle").OrderBy(x => Dist(x.Ground, ticket.Position)).FirstOrDefault();
        if (veh is not null)
        {
            _vehTicket[veh.TrackId] = ticket.Id;
            if (OnImage is not null && frame is not null && CropOf(frame, veh.TrackId, minH: 16) is { } vc)
            {
                OnImage("arrival_vehicle", ticket.Id, vc);
            }
        }

        // t_stop = lúc xe bắt đầu đứng yên; ô cần vài giây quan sát nên vé mở sau đó.
        var tStop = veh is not null && Parking.StillSince(veh.TrackId) is { } since ? Math.Min(t, (since - Origin).TotalSeconds) : t;
        _assoc.OnTicketOpened(ticket.Id, ticket.Position, tStop);
    }

    /// <summary>
    /// Gán chủ xe (docs/tech/03 mục 3.5, TUY-120). <see cref="OwnerAssociator"/> chấm và giải Hungarian theo vị trí mặt đất;
    /// ở đây chỉ giữ crop người: ai đứng trong 2 m quanh một xe được giữ tối đa <see cref="OwnerCropsPerPerson"/> crop đạt chất lượng
    /// (cách nhau ≥ 1 s, trong 20 s gần nhất), nên có cả crop trước lúc mở vé. Khi vé được gán chủ thì mới tính embedding OSNet
    /// từ crop của chủ (giữ trong RAM, xóa khi phiếu đóng); vé không gán được thì báo owner_unknown cho R1.
    /// </summary>
    private void CollectOwners(double t, BgrImage frame, List<GroundTrack> tracks, List<VisionEvent> events)
    {
        var persons = tracks.Where(x => x.Kind is "person").ToList();
        _assoc.OnPersons(t, persons.Select(p => (p.TrackId, p.Ground)));
        var vehicles = tracks.Where(x => x.Kind is "vehicle").ToList();
        foreach (var p in persons)
        {
            if (_reid is null || !vehicles.Exists(v => Dist(v.Ground, p.Ground) <= 2.0))
            {
                continue;
            }

            if (!_personCrops.TryGetValue(p.TrackId, out var list))
            {
                _personCrops[p.TrackId] = list = [];
            }

            if ((list.Count > 0 && t - list[^1].T < 1.0) || QualityCrop(frame, p.TrackId, persons) is not { } q)
            {
                continue;
            }

            list.Add((t, q.Crop, q.Quality));
            if (list.Count > OwnerCropsPerPerson)
            {
                list.RemoveAt(list.FindIndex(x => x.Quality == list.Min(y => y.Quality)));
            }
        }

        foreach (var (pid, list) in _personCrops.ToList())
        {
            list.RemoveAll(x => t - x.T > 20);
            if (list.Count == 0)
            {
                _personCrops.Remove(pid);
            }
        }

        ResolveOwners(t, events);
    }

    private void ResolveOwners(double t, List<VisionEvent> events)
    {
        foreach (var a in _assoc.Tick(t))
        {
            var now = Origin.AddSeconds(t);
            if (!a.Known)
            {
                events.Add(new VisionEvent(t, "owner", $"vé {a.TicketId}: không gán được chủ (owner_unknown)", a));
                Handle(t, now, Parking.SetOwnerKnown(a.TicketId, false, now), [], events);
                continue;
            }

            events.Add(new VisionEvent(t, "owner", $"vé {a.TicketId}: chủ {string.Join(", ", a.Owners.Select(o => $"{o.PersonId} ({o.Score:0.00})"))}", a));
            if (_reid is null)
            {
                continue;
            }

            var crops = a.Owners.SelectMany(o => _personCrops.GetValueOrDefault(o.PersonId) ?? []).OrderByDescending(c => c.Quality).Take(5).ToList();
            if (crops.Count == 0)
            {
                // Có chủ theo vị trí nhưng không có crop đủ tốt: R1 không so được, coi như chưa biết chủ.
                Handle(t, now, Parking.SetOwnerKnown(a.TicketId, false, now), [], events);
                continue;
            }

            _ownerEmb[a.TicketId] = [.. crops.Select(c => _reid.Embed(c.Crop))];
            if (OnImage is not null && _arrivalSent.Add(a.TicketId))
            {
                OnImage("arrival_person", a.TicketId, crops[0].Crop); // ảnh "người đến bằng xe" trên thẻ cảnh báo
            }
        }
    }

    /// <summary>
    /// Crop người đủ tốt để làm ReID (mục 3.5 bước 4): cao ≥ <see cref="OwnerCropMinH"/> px, không chạm mép khung, không bị người khác
    /// che (phần giao với hộp người khác ≤ 30% hộp này), không mờ (phương sai Laplacian trên ảnh xám thu nhỏ). Trả kèm điểm chất lượng.
    /// </summary>
    private (BgrImage Crop, double Quality)? QualityCrop(BgrImage frame, string trackId, List<GroundTrack> persons)
    {
        if (!_last.TryGetValue(trackId, out var l))
        {
            return null;
        }

        var b = l.Box;
        double h = b.Y2 - b.Y1, w = b.X2 - b.X1;
        if (h < OwnerCropMinH || w < 16 || b.X1 < 2 || b.Y1 < 2 || b.X2 > frame.Width - 2 || b.Y2 > frame.Height - 2)
        {
            return null;
        }

        foreach (var o in persons)
        {
            if (string.Equals(o.TrackId, trackId, StringComparison.Ordinal) || !_last.TryGetValue(o.TrackId, out var ol))
            {
                continue;
            }

            var ob = ol.Box;
            var ix = Math.Max(0, Math.Min(b.X2, ob.X2) - Math.Max(b.X1, ob.X1));
            var iy = Math.Max(0, Math.Min(b.Y2, ob.Y2) - Math.Max(b.Y1, ob.Y1));
            if (ix * iy > 0.3 * w * h)
            {
                return null;
            }
        }

        var crop = frame.Crop((int)b.X1, (int)b.Y1, (int)b.X2, (int)b.Y2);
        var sharp = Sharpness(crop);
        return sharp < OwnerCropMinSharpness ? null : (crop, h * Math.Min(1, sharp / 200));
    }

    /// <summary>Phương sai Laplacian 4 lân cận trên ảnh xám thu về cao 64 px.</summary>
    internal static double Sharpness(BgrImage crop)
    {
        var sh = 64;
        var sw = Math.Max(8, crop.Width * sh / Math.Max(crop.Height, 1));
        var g = new double[sh, sw];
        for (var y = 0; y < sh; y++)
        {
            for (var x = 0; x < sw; x++)
            {
                var o = ((y * crop.Height / sh) * crop.Stride) + ((x * crop.Width / sw) * 3);
                g[y, x] = (0.114 * crop.Data[o]) + (0.587 * crop.Data[o + 1]) + (0.299 * crop.Data[o + 2]);
            }
        }

        double sum = 0, sum2 = 0;
        var n = 0;
        for (var y = 1; y < sh - 1; y++)
        {
            for (var x = 1; x < sw - 1; x++)
            {
                var lap = g[y - 1, x] + g[y + 1, x] + g[y, x - 1] + g[y, x + 1] - (4 * g[y, x]);
                sum += lap;
                sum2 += lap * lap;
                n++;
            }
        }

        return n == 0 ? 0 : (sum2 / n) - Math.Pow(sum / n, 2);
    }

    /// <summary>
    /// Người dắt xe (mục 3.6): track người trong 1,2 m quanh xe đang chuyển động. So embedding với chủ (R1, tối đa 2 lần/giây)
    /// và cộng quãng xe đi chậm hơn 2 m/s khi có người đi cạnh (R6, dắt bộ). Chưa ước lượng "ngồi lên xe" (ridden_within_s).
    /// </summary>
    private void UpdateTakerHints(double t, BgrImage frame, List<GroundTrack> tracks)
    {
        foreach (var v in tracks.Where(x => x.Kind is "vehicle" && x.SpeedMps > 0.3))
        {
            if (!_vehTicket.TryGetValue(v.TrackId, out var tid))
            {
                continue;
            }

            var taker = tracks.Where(x => x.Kind is "person" && Dist(x.Ground, v.Ground) <= 1.2).OrderBy(x => Dist(x.Ground, v.Ground)).FirstOrDefault();
            var walked = _walked.TryGetValue(v.TrackId, out var w) ? w : (M: 0.0, Last: v.Ground);
            if (taker is not null && v.SpeedMps < 2.0)
            {
                walked.M += Dist(walked.Last, v.Ground);
            }

            _walked[v.TrackId] = (walked.M, v.Ground);
            var prev = _hints.GetValueOrDefault(v.TrackId);
            double? sim = prev?.OwnerSim;
            var isStaff = prev?.IsStaff ?? false;
            var hasOwners = _ownerEmb.TryGetValue(tid, out var owners);
            if (_reid is not null && taker is not null && (hasOwners || _staff.Count > 0)
                && (!_lastHint.TryGetValue(v.TrackId, out var lh) || t - lh >= 0.5) && CropOf(frame, taker.TrackId) is { } crop)
            {
                var e = _reid.Embed(crop);
                _takerCrop[v.TrackId] = crop;
                isStaff = _staff.Count > 0 && _staff.Values.SelectMany(x => x).Max(s => OsnetEmbedder.Cosine(e, s)) >= StaffSimThreshold;
                if (hasOwners)
                {
                    sim = owners!.Max(o => OsnetEmbedder.Cosine(e, o));
                }

                _lastHint[v.TrackId] = t;
            }

            var hint = new TakerHint(sim, IsStaff: isStaff, RiddenWithinS: null, WalkedDistanceM: Math.Round(walked.M, 2));
            if (prev is null || prev.OwnerSim != sim || hint.WalkedDistanceM - prev.WalkedDistanceM >= 0.5)
            {
                _replay.Add(Json(new { at = Math.Round(t, 2), type = "hint", track = v.TrackId, owner_sim = sim is null ? (double?)null : Math.Round(sim.Value, 3), walked_m = hint.WalkedDistanceM }));
            }

            _hints[v.TrackId] = hint;
            Parking.Hint(v.TrackId, hint);
        }
    }

    private BgrImage? CropOf(BgrImage frame, string trackId, int minH = 48)
    {
        if (!_last.TryGetValue(trackId, out var l))
        {
            return null;
        }

        var b = l.Box;
        return b.Y2 - b.Y1 < minH || b.X2 - b.X1 < 16 ? null : frame.Crop((int)b.X1, (int)b.Y1, (int)b.X2, (int)b.Y2);
    }

    private Pt? Ground(BgrImage frame, double x, double y)
    {
        var n = new Pt(x / frame.Width, y / frame.Height);
        return _layout.ImageToGround.InFront(n) ? _layout.ImageToGround.Apply(n) : null;
    }

    private double Speed(string id, double t, Pt p)
    {
        if (!_hist.TryGetValue(id, out var q))
        {
            _hist[id] = q = new Queue<(double, Pt)>();
        }

        q.Enqueue((t, p));
        while (q.Count > 1 && t - q.Peek().T > 1.0)
        {
            q.Dequeue();
        }

        var first = q.Peek();
        return t - first.T > 1e-6 ? Dist(first.P, p) / (t - first.T) : 0;
    }

    private void Replay(double t, string id, string kind, Pt g)
    {
        var pos = new[] { Math.Round(g.X, 3), Math.Round(g.Y, 3) };
        if (_alive.Add(id))
        {
            if (kind is "vehicle")
            {
                VehicleTracksSeen++;
            }
            else
            {
                PersonTracksSeen++;
            }

            _replay.Add(Json(new { at = Math.Round(t, 2), type = "appear", track = id, kind, pos }));
        }
        else
        {
            _replay.Add(Json(new { at = Math.Round(t, 2), type = "move", track = id, to = pos, seconds = 0.01 }));
        }
    }

    private static string Json(object o) => JsonSerializer.Serialize(o);

    private static double Dist(Pt a, Pt b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
