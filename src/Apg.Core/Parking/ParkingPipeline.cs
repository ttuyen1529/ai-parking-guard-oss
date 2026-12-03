using Apg.Core.Events;
using Apg.Core.Geometry;

namespace Apg.Core.Parking;

/// <summary>Một track trong khung, đã chiếu ra mét (footprint = giữa cạnh đáy bbox qua homography).</summary>
/// <param name="Kind">"vehicle" hoặc "person".</param>
/// <param name="SpeedMps">Tốc độ mặt đất làm mượt 1 s; dùng để biết xe đứng yên.</param>
public sealed record GroundTrack(string TrackId, string Kind, Pt Ground, double SpeedMps = 0);

/// <summary>Cấu hình hình học của một camera, toàn bộ bằng mét.</summary>
public sealed record CameraLayout(
    string CameraId,
    IReadOnlyList<(string SlotId, IReadOnlyList<Pt> Polygon)> Slots,
    IReadOnlyList<ExitLine> Exits,
    IReadOnlyList<ExitLine> DoorLines,
    IReadOnlyList<DoorRule> DoorRules);

/// <summary>Thông tin về người dắt xe do tầng ReID/nhân viên cung cấp (owner association, docs/tech/03 mục 3.5).</summary>
public sealed record TakerHint(double? OwnerSim, bool IsStaff, double? RiddenWithinS = null, double WalkedDistanceM = 0);

public abstract record PipelineOutput(DateTimeOffset At);

public sealed record SlotChanged(DateTimeOffset At, SlotChange Change) : PipelineOutput(At);

public sealed record TicketChanged(DateTimeOffset At, TicketChange Change) : PipelineOutput(At);

public sealed record DoorExited(DateTimeOffset At, DoorExit Exit) : PipelineOutput(At);

public sealed record DepartureScored(DateTimeOffset At, string DepartureId, Departure Departure, Ticket Ticket, DepartureFeatures Features, DepartureScore Score)
    : PipelineOutput(At);

/// <summary>
/// Ghép các phần MVP-1 cho một camera bãi xe (docs/tech/01 mục 1.4): track → bằng chứng ô → ô đỗ → vé; track xe vượt vạch
/// → lượt rời → đặc trưng (R8 từ sổ cửa, R1 từ gợi ý ReID) → điểm. Hàm thuần theo thời điểm đầu vào, dùng chung cho
/// apg-edge (MVP-1) và tools/Replay. Không gửi cảnh báo: đầu ra <see cref="DepartureScored"/> đi qua
/// <see cref="DepartureAlertBridge"/> và AlertManager ở tầng trên.
/// </summary>
public sealed class ParkingPipeline
{
    private readonly CameraLayout _layout;
    private readonly Func<string, string> _newId;
    private readonly Dictionary<string, SlotTracker> _slots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Pt Pos, string TrackId)> _slotLastVehicle = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _trackTicket = new(StringComparer.Ordinal);
    private readonly DepartureDetector _departures;
    private readonly Dictionary<string, TakerHint> _hints = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Pt> _trackStart = new(StringComparer.Ordinal);

    public ParkingPipeline(CameraLayout layout, Func<string, string> newId, DepartureScorer? scorer = null, DoorExitLedger? doorExits = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _newId = newId;
        Scorer = scorer ?? new DepartureScorer();
        DoorExits = doorExits ?? new DoorExitLedger(() => newId("dx"));
        Tickets = new TicketBook(() => newId("tkt"));
        _departures = new DepartureDetector(layout.Exits);
        foreach (var (id, _) in layout.Slots)
        {
            _slots[id] = new SlotTracker(id);
        }
    }

    public DepartureScorer Scorer { get; set; }

    public TicketBook Tickets { get; }

    public DoorExitLedger DoorExits { get; }

    /// <summary>Camera cửa có đang khỏe không (R8 chỉ tính khi khỏe).</summary>
    public bool DoorCameraHealthy { get; set; } = true;

    public bool Armed { get; set; }

    public bool StaffMode
    {
        get => Tickets.StaffMode;
        set => Tickets.StaffMode = value;
    }

    public IReadOnlyDictionary<string, SlotTracker> Slots => _slots;

    public void Hint(string vehicleTrackId, TakerHint hint) => _hints[vehicleTrackId] = hint;

    /// <summary>Kết quả gán chủ cho vé (TUY-120). Trả thay đổi vé để tầng trên phát đi (apg-edge lưu owner_status).</summary>
    public IReadOnlyList<PipelineOutput> SetOwnerKnown(string ticketId, bool known, DateTimeOffset at) =>
        Tickets.SetOwnerKnown(ticketId, known) is { } u ? [new TicketChanged(at, u)] : [];

    /// <summary>Một khung đã qua detector + tracker + homography.</summary>
    public IReadOnlyList<PipelineOutput> OnFrame(DateTimeOffset ts, IReadOnlyList<GroundTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var outs = new List<PipelineOutput>();
        var vehicles = tracks.Where(t => string.Equals(t.Kind, "vehicle", StringComparison.Ordinal)).ToList();

        // 1. Bằng chứng cho từng ô.
        foreach (var (slotId, poly) in _layout.Slots)
        {
            var inSlot = vehicles.FirstOrDefault(v => Contains(poly, v.Ground));
            var obs = new SlotObservation(slotId, ts, inSlot is null ? SlotEvidence.Empty : SlotEvidence.Vehicle,
                inSlot is null ? null : StillFor(inSlot, ts));
            if (inSlot is not null)
            {
                _slotLastVehicle[slotId] = (inSlot.Ground, inSlot.TrackId);
            }

            if (_slots[slotId].Observe(obs) is { } ch)
            {
                outs.Add(new SlotChanged(ts, ch));
                outs.AddRange(OnSlotChange(ch, ts));
            }
        }

        // 2. Lượt rời.
        foreach (var v in vehicles)
        {
            _trackStart.TryAdd(v.TrackId, v.Ground);
            if (_departures.Update(v.TrackId, new TrackPoint(ts, v.Ground)) is { } dep)
            {
                outs.AddRange(OnDeparture(dep, _trackStart[v.TrackId], ts));
            }
        }

        // 3. Người qua vạch cửa (khi không có sự kiện đầu ghi).
        foreach (var p in tracks.Where(t => string.Equals(t.Kind, "person", StringComparison.Ordinal)))
        {
            foreach (var door in _layout.DoorLines)
            {
                if (DoorExits.OnPersonTrack(_layout.CameraId, p.TrackId, p.Ground, ts, door) is { } x)
                {
                    outs.Add(new DoorExited(ts, x));
                }
            }
        }

        UpdateStill(vehicles, ts);
        return outs;
    }

    public IReadOnlyList<PipelineOutput> OnNvrEvent(NvrEvent ev, string doorCameraId)
    {
        ArgumentNullException.ThrowIfNull(ev);
        return DoorExits.OnNvrEvent(ev, doorCameraId, _layout.DoorRules) is { } x ? [new DoorExited(ev.TsReceived, x)] : [];
    }

    public IReadOnlyList<PipelineOutput> Tick(DateTimeOffset now)
    {
        var outs = new List<PipelineOutput>();
        foreach (var s in _slots.Values)
        {
            if (s.Advance(now) is { } ch)
            {
                outs.Add(new SlotChanged(now, ch));
                outs.AddRange(OnSlotChange(ch, now));
            }
        }

        outs.AddRange(Tickets.Tick(now).Select(c => new TicketChanged(now, c)));
        DoorExits.Prune(now);
        return outs;
    }

    private IEnumerable<PipelineOutput> OnSlotChange(SlotChange ch, DateTimeOffset ts)
    {
        if (ch.To == SlotState.Occupied && _slotLastVehicle.TryGetValue(ch.SlotId, out var v))
        {
            // Cùng track xe đã có vé ở ô khác: chuyển vé, không mở vé mới.
            if (_trackTicket.TryGetValue(v.TrackId, out var tid) && Tickets.Open.Any(t => string.Equals(t.Id, tid, StringComparison.Ordinal) && !string.Equals(t.SlotId, ch.SlotId, StringComparison.Ordinal))
                && Tickets.Relocate(tid, ch.SlotId, v.Pos) is { } moved)
            {
                yield return new TicketChanged(ts, moved);
            }
            else if (Tickets.OnSlotOccupied(_layout.CameraId, ch.SlotId, v.Pos, ts, ownerKnown: true) is { } opened)
            {
                _trackTicket[v.TrackId] = opened.Ticket.Id;
                yield return new TicketChanged(ts, opened);
            }
        }

        if (ch.To == SlotState.Empty && Tickets.OnSlotVacated(ch.SlotId, ts) is { } vacated)
        {
            yield return new TicketChanged(ts, vacated);
        }
    }

    private IEnumerable<PipelineOutput> OnDeparture(Departure dep, Pt trackStart, DateTimeOffset ts)
    {
        var ticket = Tickets.Match(trackStart);
        if (ticket is null)
        {
            yield break; // xe không có vé (vừa ghé qua, xe đi ngang) thì không chấm
        }

        var id = _newId("dep");
        _hints.TryGetValue(dep.TrackId, out var hint);
        var features = new DepartureFeatures(
            OwnerSim: hint?.OwnerSim,
            OwnerKnown: ticket.OwnerKnown && hint?.OwnerSim is not null,
            TakerIsStaff: hint?.IsStaff ?? false,
            RiddenWithinS: hint?.RiddenWithinS,
            WalkedDistanceM: hint?.WalkedDistanceM ?? 0,
            DoorExitBeforeS: _layout.DoorRules.Count > 0 || _layout.DoorLines.Count > 0 ? DoorExits.Consume(dep.FirstOutAt, id) : null,
            DoorCameraHealthy: DoorCameraHealthy && (_layout.DoorRules.Count > 0 || _layout.DoorLines.Count > 0),
            DwellMin: ticket.DwellMin(dep.FirstOutAt),
            Armed: Armed,
            StaffMode: StaffMode);
        var score = Scorer.Score(features);
        var change = Tickets.OnDeparture(ticket.Id, score, ts);
        yield return new DepartureScored(ts, id, dep, change.Ticket, features, score);
        yield return new TicketChanged(ts, change);
    }

    private readonly Dictionary<string, (Pt Pos, DateTimeOffset Since)> _still = new(StringComparer.Ordinal);

    /// <summary>Xe đứng yên từ lúc nào (dùng làm t_stop cho gán chủ, TUY-120); null nếu chưa thấy track.</summary>
    public DateTimeOffset? StillSince(string vehicleTrackId) => _still.TryGetValue(vehicleTrackId, out var s) ? s.Since : null;

    private double StillFor(GroundTrack v, DateTimeOffset ts) =>
        _still.TryGetValue(v.TrackId, out var s) && Dist(s.Pos, v.Ground) < 0.3 ? (ts - s.Since).TotalSeconds : 0;

    private void UpdateStill(List<GroundTrack> vehicles, DateTimeOffset ts)
    {
        foreach (var v in vehicles)
        {
            if (!_still.TryGetValue(v.TrackId, out var s) || Dist(s.Pos, v.Ground) >= 0.3)
            {
                _still[v.TrackId] = (v.Ground, ts);
            }
        }
    }

    private static bool Contains(IReadOnlyList<Pt> poly, Pt p)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < ((poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y)) + poly[i].X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static double Dist(Pt a, Pt b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
