using System.Threading.Channels;
using Apg.Core.Alerts;
using Apg.Core.Events;
using Apg.Core.Rules;
using Apg.Core.Schedule;
using Apg.Edge.Api;
using Apg.Edge.Db;
using Apg.Edge.Devices;
using Apg.Edge.Media;
using Apg.Edge.Realtime;

namespace Apg.Edge.Engine;

/// <summary>
/// Vòng xử lý duy nhất của edge: sự kiện đầu ghi → R0 → alert manager → DB + WebSocket.
/// Mọi trạng thái của luật và cảnh báo chỉ được chạm trên vòng này (gửi việc qua <see cref="InvokeAsync{T}"/>),
/// nên Core không cần khóa. Đồng hồ quét 1 s cho R0 tự đóng, nhắc chuông, unacknowledged và đổi trạng thái armed.
/// </summary>
public sealed class GuardEngine : BackgroundService
{
    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly SiteStore _site;
    private readonly DeviceStore _devices;
    private readonly EventStore _events;
    private readonly StreamHub _hub;
    private readonly AlertMapper _mapper;
    private readonly MediaService _media;
    private readonly EdgeOptions _options;
    private readonly SnapshotFetcher _snapshots;
    private readonly CalibrationStore _calibration;
    private readonly ZoneStore _zones;
    private readonly TicketStore _tickets;
    private readonly ReviewStore _review;
    private readonly Core.Parking.DoorExitLedger _doorExits;
    private readonly TimeProvider _time;
    private readonly ILogger<GuardEngine> _log;
    private readonly R0Intrusion _r0;
    private readonly AlertManager _alerts;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (string DeviceId, Channel<NvrEvent> Events)> _taps = new();
    private readonly Dictionary<string, SystemStatusItem> _system = new(StringComparer.Ordinal);
    private Snapshot? _cache;
    private bool? _lastArmed;
    private DateTimeOffset _lastCleanup;
    private DateTimeOffset _lastMonitoringSample;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string State, DateTimeOffset Since)> _slotStates = new(StringComparer.Ordinal);

    public GuardEngine(SiteStore site, DeviceStore devices, EventStore events, StreamHub hub, AlertMapper mapper,
        MediaService media, SnapshotFetcher snapshots, CalibrationStore calibration, ZoneStore zones, TicketStore tickets,
        ReviewStore review, EdgeOptions options, TimeProvider time, ILogger<GuardEngine> log)
    {
        _site = site;
        _devices = devices;
        _events = events;
        _hub = hub;
        _mapper = mapper;
        _media = media;
        _options = options;
        _snapshots = snapshots;
        _calibration = calibration;
        _zones = zones;
        _tickets = tickets;
        _review = review;
        _doorExits = new Core.Parking.DoorExitLedger(() => Core.Ids.New("dx", time));
        _time = time;
        _log = log;
        _r0 = new R0Intrusion(() => Core.Ids.New("inc", time));
        _alerts = new AlertManager(() => Core.Ids.New("alt", time));
        _alerts.Restore(events.OpenAlerts());
        _lastCleanup = time.GetUtcNow();
    }

    public IReadOnlyList<SystemStatusItem> SystemStatus
    {
        get
        {
            lock (_system)
            {
                return [.. _system.Values.Where(s => s.Status != ComponentStatus.Ok)];
            }
        }
    }

    /// <summary>Gửi việc vào vòng xử lý và chờ kết quả.</summary>
    public Task<T> InvokeAsync<T>(Func<T> fn)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Writer.TryWrite(() =>
        {
            try
            {
                tcs.SetResult(fn());
            }
#pragma warning disable CA1031 // chuyển lỗi về cho bên gọi
            catch (Exception ex)
#pragma warning restore CA1031
            {
                tcs.SetException(ex);
            }

            return Task.CompletedTask;
        });
        return tcs.Task;
    }

    public void Post(string deviceId, NvrEvent ev)
    {
        foreach (var tap in _taps.Values)
        {
            if (string.Equals(tap.DeviceId, deviceId, StringComparison.Ordinal))
            {
                tap.Events.Writer.TryWrite(ev);
            }
        }

        _work.Writer.TryWrite(() =>
        {
            HandleEvent(deviceId, ev);
            return Task.CompletedTask;
        });
    }

    /// <summary>Bắt đầu ghi lại sự kiện thô của một đầu ghi cho tới khi gọi <see cref="StopTap"/> (lượt nghiệm thu).</summary>
    public Guid StartTap(string deviceId)
    {
        var id = Guid.NewGuid();
        _taps[id] = (deviceId, Channel.CreateBounded<NvrEvent>(new BoundedChannelOptions(5000) { FullMode = BoundedChannelFullMode.DropOldest }));
        return id;
    }

    public IReadOnlyList<NvrEvent> StopTap(Guid id)
    {
        if (!_taps.TryRemove(id, out var tap))
        {
            return [];
        }

        tap.Events.Writer.TryComplete();
        var list = new List<NvrEvent>();
        while (tap.Events.Reader.TryRead(out var e))
        {
            list.Add(e);
        }

        return list;
    }

    /// <summary>
    /// Nghe sự kiện thô của một đầu ghi trong một khoảng (bước lắp đặt "đi qua vùng để thử", 06 mục 6.5 event-test).
    /// Không ảnh hưởng xử lý R0 bình thường.
    /// </summary>
    public async Task<IReadOnlyList<NvrEvent>> ListenAsync(string deviceId, TimeSpan duration, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var tap = (DeviceId: deviceId, Events: Channel.CreateBounded<NvrEvent>(new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest }));
        _taps[id] = tap;
        try
        {
            await Task.Delay(duration, _time, ct).ConfigureAwait(false);
        }
        finally
        {
            _taps.TryRemove(id, out _);
            tap.Events.Writer.TryComplete();
        }

        var list = new List<NvrEvent>();
        while (tap.Events.Reader.TryRead(out var e))
        {
            list.Add(e);
        }

        return list;
    }

    /// <summary>Cấu hình (site, lịch, camera) đã đổi: nạp lại ở lần xử lý kế tiếp và báo site.updated.</summary>
    public void Invalidate()
    {
        // Bỏ cache ngay để API trả về giá trị mới trong cùng request; site.updated phát trên vòng xử lý.
        _cache = null;
        _work.Writer.TryWrite(() =>
        {
            _cache = null;
            PublishSite();
            return Task.CompletedTask;
        });
    }

    public void SetComponentStatus(string component, ComponentStatus status, string? code, string? message)
    {
        SystemStatusItem item;
        lock (_system)
        {
            if (_system.TryGetValue(component, out var cur) && cur.Status == status && string.Equals(cur.Code, code, StringComparison.Ordinal))
            {
                return;
            }

            item = new SystemStatusItem(component, status, code, message, _time.GetUtcNow());
            _system[component] = item;
        }

        _hub.Publish("system.status", item);
    }

    public SiteDto SiteDto()
    {
        var s = Load();
        var now = _time.GetUtcNow();
        var armed = AnyArmed(s, now);
        DateTimeOffset? next = null;
        foreach (var cam in s.Cameras.Where(c => c.Enabled))
        {
            var n = Armed.NextChange(s.Schedule, s.Site.Monitoring, cam.RoleEnum, cam.PolicyEnum, now);
            if (n is { } v && (next is null || v < next))
            {
                next = v;
            }
        }

        if (s.Cameras.Count == 0)
        {
            next = Armed.NextChange(s.Schedule, s.Site.Monitoring, CameraRole.Parking, ArmedPolicy.Schedule, now);
        }

        var r = s.Site;
        return new SiteDto(r.Id, r.Name, r.Timezone, Enum.Parse<SiteMode>(r.Mode.Replace("_", "", StringComparison.Ordinal), true),
            Enum.Parse<AlertMode>(r.AlertMode, true), Enum.Parse<AlertMode>(r.R0Mode, true), r.MonitoringEnabled,
            r.PauseUntil > now ? r.PauseUntil : null, r.UnattendedUntil > now ? r.UnattendedUntil : null, r.RetentionHours,
            EffectiveShadow(r) ? r.ShadowStartedAt : null, r.ShadowTargetDays, armed, next);
    }

    /// <summary>
    /// Quán đang chạy thử hay chưa: quán chỉ trông ngoài giờ (MVP-0) theo <c>r0_mode</c>, quán đủ AI theo <c>alert_mode</c>.
    /// Web dùng cùng quy tắc để hiện "Chạy thử ngày X/14".
    /// </summary>
    public static bool EffectiveShadow(SiteStore.SiteRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return string.Equals(r.Mode, "full", StringComparison.Ordinal)
            ? string.Equals(r.AlertMode, "shadow", StringComparison.Ordinal)
            : r.R0Shadow;
    }

    public bool IsCalibrated(string cameraId) => Load().Calibrated.Contains(cameraId);

    /// <summary>Ô đỗ đã vẽ kèm trạng thái. Chưa có apg-vision thì mọi ô là "unknown" (không đoán).</summary>
    public IReadOnlyList<SlotViewDto> SlotViews()
    {
        var s = Load();
        var open = _tickets.OpenTickets();
        return [.. s.SlotZones.Select(z =>
        {
            var st = _slotStates.TryGetValue(z.Id, out var v) ? v : ("unknown", _time.GetUtcNow());
            return new SlotViewDto(z.Id, z.Label ?? z.Id, z.CameraId, st.Item1,
                open.FirstOrDefault(t => string.Equals(t.SlotId, z.Id, StringComparison.Ordinal))?.Id, z.DepthOrder, z.PointsImg, st.Item2);
        })];
    }

    public bool IsArmed(DeviceStore.CameraRow cam)
    {
        ArgumentNullException.ThrowIfNull(cam);
        var s = Load();
        return cam.Enabled && Armed.IsArmed(s.Schedule, s.Site.Monitoring, cam.RoleEnum, cam.PolicyEnum, _time.GetUtcNow());
    }

    public Task<IReadOnlyList<AlertDto>> OpenAlertsAsync() =>
        InvokeAsync<IReadOnlyList<AlertDto>>(() => [.. _alerts.Open.Select(_mapper.Map)]);

    public Task<AlertDto?> AcknowledgeAsync(string id, string clientId) => InvokeAsync(() =>
    {
        var fx = _alerts.Acknowledge(id, _time.GetUtcNow());
        if (fx.Count > 0)
        {
            _events.SetAcknowledgedBy(id, clientId);
        }

        Apply(fx);
        return _alerts.Get(id) is { } a ? _mapper.Map(a) : PersistedDto(id);
    });

    public Task<AlertDto?> ResolveAsync(string id, Resolution resolution, string? note, string clientId) => InvokeAsync(() =>
    {
        var now = _time.GetUtcNow();
        var fx = _alerts.Resolve(id, resolution, clientId, now);
        foreach (var u in fx.OfType<AlertUpdated>())
        {
            _events.UpsertAlert(u.Alert, note);

            // TUY-124: phản hồi trên thẻ lượt rời được lưu làm nhãn shadow mode.
            if (u.Alert is { SourceType: AlertSourceType.Departure, SourceId: { } dep })
            {
                _review.LabelFromCounter(dep, resolution, clientId);
            }

            // TUY-127: sự cố được xác nhận (trộm / đáng ngờ đã kiểm tra) thì giữ ảnh và clip 30 ngày, quá hạn lưu trữ thường.
            if (resolution is Resolution.Theft or Resolution.SuspiciousChecked)
            {
                _media.Pin("alert", u.Alert.Id);
                if (u.Alert.SourceId is { } src)
                {
                    _media.Pin(u.Alert.SourceType == AlertSourceType.Departure ? "departure" : "incident", src);
                }
            }

            if (u.Alert is { SourceType: AlertSourceType.Incident, SourceId: { } inc } && _r0.Close(inc, now) is { } closed)
            {
                PersistIncident(closed.Incident);
            }
        }

        Apply(fx.Where(e => e is not AlertUpdated).ToList());
        foreach (var u in fx.OfType<AlertUpdated>())
        {
            _hub.Publish("alert.updated", _mapper.Map(u.Alert));
        }

        return _alerts.Get(id) is { } a ? _mapper.Map(a) : PersistedDto(id);
    });

    /// <summary>Cảnh báo thử tới mọi kênh (POST /settings/alerts/test): một cảnh báo hệ thống, không có nguồn.</summary>
    public Task<AlertDto> TestAlertAsync() => InvokeAsync(() =>
    {
        var fx = _alerts.Raise(new AlertRequest(AlertSourceType.System, null, AlertLevel.Alert, "alert_test",
            "Cảnh báo thử: chuông quầy đang hoạt động", null, Shadow: false), _time.GetUtcNow());
        Apply(fx);
        return _mapper.Map(fx.OfType<AlertCreated>().Single().Alert);
    });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        var ticker = Task.Run(async () =>
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                _work.Writer.TryWrite(() =>
                {
                    Tick();
                    return Task.CompletedTask;
                });
            }
        }, stoppingToken);

        await foreach (var job in _work.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await job().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // một lỗi không được làm dừng vòng cảnh báo
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.LogError(ex, "Lỗi trong vòng xử lý engine");
            }
        }

        await ticker.ConfigureAwait(false);
    }

    private void HandleEvent(string deviceId, NvrEvent ev)
    {
        if (ev.Kind == NvrEventKind.Heartbeat)
        {
            return;
        }

        var s = Load();
        var cam = s.Cameras.FirstOrDefault(c => string.Equals(c.DeviceId, deviceId, StringComparison.Ordinal) && c.Channel == ev.Channel);
        if (cam is null || !cam.Enabled)
        {
            _events.SaveNvrEvent(ev, null);
            return;
        }

        // Sự kiện đầu ghi đánh thức apg-vision của camera này (chế độ hoạt động 45 s, docs/tech/02 mục 2.7).
        if (ev.State != EventState.Stop)
        {
            NvrEventOnCamera?.Invoke(cam.Id);
        }

        // R8: người ra cửa theo sự kiện vượt vạch của đầu ghi trên camera cửa.
        if (cam.RoleEnum == CameraRole.Door && _doorExits.OnNvrEvent(ev, cam.Id, s.DoorRules) is { } exit)
        {
            _tickets.SaveDoorExit(exit);
            DoorExitRecorded?.Invoke(exit);
        }

        var ctx = new CameraContext(cam.Id, cam.Name, Armed.IsArmed(s.Schedule, s.Site.Monitoring, cam.RoleEnum, cam.PolicyEnum, ev.TsReceived),
            AllowRawMotion: s.AllowRawMotion);
        var result = _r0.Handle(ev, ctx);
        _events.SaveNvrEvent(ev, result.Changes.Count > 0 ? result.Changes[0].Incident.Id : null);

        foreach (var change in result.Changes)
        {
            PersistIncident(change.Incident);
            if (R0AlertBridge.ToAlert(change, cam.Name, s.Site.R0Shadow, ShopSchedule.VietnamTime) is { } req)
            {
                Apply(_alerts.Raise(req, _time.GetUtcNow()));
            }
        }

        var dev = s.Devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.Ordinal));
        foreach (var snap in result.Snapshots)
        {
            if (dev is not null)
            {
                _ = FetchSnapshotAsync(dev, cam, snap);
            }
        }
    }

    private async Task FetchSnapshotAsync(DeviceStore.DeviceRow dev, DeviceStore.CameraRow cam, SnapshotRequest req)
    {
        try
        {
            if (req.Delay > TimeSpan.Zero)
            {
                await Task.Delay(req.Delay, _time).ConfigureAwait(false);
            }

            var jpeg = await _snapshots.FetchAsync(dev, cam.Channel, CancellationToken.None).ConfigureAwait(false);
            if (jpeg is null)
            {
                return;
            }

            _media.Save("snapshot", "incident", req.IncidentId, jpeg, "image/jpeg");
            // Báo giao diện có ảnh mới cho cảnh báo của incident này.
            _work.Writer.TryWrite(() =>
            {
                foreach (var a in _alerts.Open.Where(a => string.Equals(a.SourceId, req.IncidentId, StringComparison.Ordinal)))
                {
                    _hub.Publish("alert.updated", _mapper.Map(a));
                }

                return Task.CompletedTask;
            });
        }
#pragma warning disable CA1031 // ảnh chụp là phụ; lỗi không được ảnh hưởng cảnh báo
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.LogWarning(ex, "Không lấy được ảnh chụp {Camera}", cam.Id);
        }
    }

    private void Tick()
    {
        var now = _time.GetUtcNow();
        foreach (var closed in _r0.Sweep(now))
        {
            PersistIncident(closed.Incident);
        }

        Apply(_alerts.Tick(now));
        _doorExits.Prune(now);

        var armed = AnyArmed(Load(), now);
        if (_lastArmed != armed)
        {
            if (_lastArmed is not null)
            {
                PublishSite();
            }

            _lastArmed = armed;
        }

        // Thời gian giám sát thực (08 mục 8.4): mỗi phút đang giám sát ghi 1 nếu mọi thành phần ok.
        if (armed && now - _lastMonitoringSample >= TimeSpan.FromMinutes(1))
        {
            _lastMonitoringSample = now;
            _review.RecordMonitoring(now, SystemStatus.Count == 0);
        }

        if (now - _lastCleanup > TimeSpan.FromMinutes(10))
        {
            _lastCleanup = now;
            var n = _media.Cleanup();
            _events.PurgeOldEvents(now);
            foreach (var day in _review.SamplePendingDays(Load().Schedule.Zone))
            {
                var discarded = day.UnsampledSilent.Sum(d => _media.DeleteFor("departure", d));
                _log.LogInformation("Shadow mode: lấy mẫu ngày {Day}: {Alerted} báo, {Random}/{Silent} silent, {Lost} vé lost, {Staged} dàn dựng; xóa {Discarded} clip không lấy mẫu",
                    day.Day, day.Alerted, day.RandomUnalerted, day.SilentTotal, day.LostTicket, day.Staged, discarded);
            }

            if (n > 0)
            {
                _log.LogInformation("Đã xóa {Count} media hết hạn", n);
            }
        }
    }

    /// <summary>Lần ra cửa từ sự kiện đầu ghi (R8): VisionSupervisor chuyển cho apg-vision của các camera bãi xe.</summary>
    public Action<Core.Parking.DoorExit>? DoorExitRecorded { get; set; }

    /// <summary>Có sự kiện đầu ghi (không phải Stop) trên camera: VisionSupervisor đánh thức apg-vision của camera đó.</summary>
    public Action<string>? NvrEventOnCamera { get; set; }

    /// <summary>Tin từ apg-vision (TUY-115): lưu vé/lượt rời/lần ra cửa, cập nhật ô, cảnh báo lượt rời qua AlertManager.</summary>
    public Task OnVisionAsync(Core.Parking.VisionOut m) => InvokeAsync(() =>
    {
        try
        {
            HandleVision(m);
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or ArgumentException)
        {
            _log.LogWarning(e, "Bỏ tin apg-vision {Type} của {Camera}", m.Type, m.CameraId);
        }

        return 0;
    });

    private void HandleVision(Core.Parking.VisionOut m)
    {
        switch (m.Type)
        {
            case "ticket" when m.Ticket is { } t:
                _tickets.UpsertTicket(t);
                _hub.Publish(m.Change switch { "opened" => "ticket.created", "closed" => "ticket.closed", _ => "ticket.updated" },
                    (object?)_tickets.Ticket(t.Id)?.Ticket ?? t);
                break;
            case "slot" when m.Slot is { } s:
                _slotStates[s.SlotId] = (EnumText.Snake(s.To), m.At);
                if (SlotViews().FirstOrDefault(v => string.Equals(v.Id, s.SlotId, StringComparison.Ordinal)) is { } view)
                {
                    _hub.Publish("slot.updated", view);
                }

                break;
            case "door_exit" when m.DoorExit is { } dx:
                _tickets.SaveDoorExit(dx);
                break;
            case "clip" when m is { DepartureId: { } depId, ClipPath: { } path }:
                SaveClip(depId, path);
                break;
            case "image" when m is { ImageKind: { } kind, OwnerId: { } owner, ImagePath: { } img }:
                SaveImage(kind, owner, img);
                break;
            case "departure" when m is { DepartureId: { } id, Departure: { } d, Ticket: { } tk, Features: { } f, Score: { } sc }:
                // Shadow mode (TUY-126): mặc định không báo thật cho tới khi cổng phát hành đạt và chủ bật vision.live.
                var shadow = !_site.GetSetting("vision.live", false);
                _tickets.UpsertTicket(tk);
                _tickets.SaveDeparture(id, d, tk.Id, f, sc, shadow, m.Lighting is "day" or "ir" ? m.Lighting : null);
                if (Core.Parking.DepartureAlertBridge.ToAlert(id, tk, sc, m.CameraId, shadow) is { } req)
                {
                    Apply(_alerts.Raise(req, _time.GetUtcNow()));
                }

                break;
        }
    }

    /// <summary>
    /// Clip MP4 apg-vision vừa cắt: mã hóa vào media (kind clip, owner departure, hết hạn theo retention), gắn vào lượt rời, xóa file tạm.
    /// Chỉ nhận file trong thư mục vision của DataDir.
    /// </summary>
    /// <summary>Ảnh JPEG của apg-vision (TUY-124): mã hóa vào media, gắn vào phiếu hoặc lượt rời, báo lại thẻ cảnh báo đang mở.</summary>
    private void SaveImage(string kind, string ownerId, string path)
    {
        var (mediaKind, ownerType) = kind switch
        {
            "arrival_vehicle" => ("crop_vehicle", "ticket"),
            "arrival_person" => ("crop_person", "ticket"),
            "taker" => ("crop_person", "departure"),
            "snapshot" => ("snapshot", "departure"),
            _ => (null, null),
        };
        if (mediaKind is null || !InVisionDir(path, ".jpg"))
        {
            _log.LogWarning("Bỏ ảnh apg-vision {Kind}: {Path}", kind, path);
            return;
        }

        try
        {
            var id = _media.Save(mediaKind, ownerType!, ownerId, File.ReadAllBytes(path), "image/jpeg");
            if (ownerType is "ticket")
            {
                _tickets.SetTicketImage(ownerId, mediaKind, id);
            }
            else if (_alerts.Open.FirstOrDefault(a => a.SourceType == AlertSourceType.Departure && string.Equals(a.SourceId, ownerId, StringComparison.Ordinal)) is { } alert)
            {
                _hub.Publish("alert.updated", _mapper.Map(alert)); // thẻ đang hiện cập nhật ảnh người dắt xe
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private bool InVisionDir(string path, string ext)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(Path.Combine(_options.DataDir, "vision")) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
    }

    private void SaveClip(string departureId, string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(Path.Combine(_options.DataDir, "vision")) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !full.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            _log.LogWarning("Bỏ clip ngoài thư mục vision: {Path}", path);
            return;
        }

        try
        {
            var id = _media.Save("clip", "departure", departureId, File.ReadAllBytes(full), "video/mp4");
            _tickets.SetDepartureClip(departureId, id);
        }
        finally
        {
            File.Delete(full);
        }
    }

    private void Apply(IReadOnlyList<AlertEffect> effects)
    {
        foreach (var e in effects)
        {
            switch (e)
            {
                case AlertCreated c:
                    _events.UpsertAlert(c.Alert);
                    _hub.Publish("alert.created", _mapper.Map(c.Alert));
                    break;
                case AlertUpdated u:
                    _events.UpsertAlert(u.Alert);
                    _hub.Publish("alert.updated", _mapper.Map(u.Alert));
                    break;
                case PlaySound p:
                    _hub.Publish("sound.play", new { sound = EnumText.Snake(p.Sound), alert_id = p.AlertId, repeat = p.Repeat ? 1 : 0 });
                    break;
            }
        }
    }

    private void PersistIncident(Incident i)
    {
        var shadow = Load().Site.R0Shadow;
        _events.UpsertIncident(i, shadow);
        _hub.Publish("incident.updated", new { id = i.Id, rule = i.Rule, camera_id = i.CameraId, event_count = i.EventCount, last_event_at = i.LastEventAt });
    }

    private void PublishSite() => _hub.Publish("site.updated", SiteUpdatedPayload());

    /// <summary>site.updated = các trường của Site + <c>staff_mode</c> (phẳng, như kiểu <c>Site &amp; {staff_mode}</c> ở web).</summary>
    public System.Text.Json.Nodes.JsonObject SiteUpdatedPayload()
    {
        var obj = System.Text.Json.JsonSerializer.SerializeToNode(SiteDto(), Json.ApiJson.Options)!.AsObject();
        obj["staff_mode"] = System.Text.Json.JsonSerializer.SerializeToNode(_site.GetStaffMode(), Json.ApiJson.Options);
        return obj;
    }

    private AlertDto? PersistedDto(string id) => _events.Alert(id) is { } row ? _mapper.Map(row) : null;

    private static bool AnyArmed(Snapshot s, DateTimeOffset now) =>
        s.Cameras.Count == 0
            ? Armed.IsArmed(s.Schedule, s.Site.Monitoring, CameraRole.Parking, ArmedPolicy.Schedule, now)
            : s.Cameras.Any(c => c.Enabled && Armed.IsArmed(s.Schedule, s.Site.Monitoring, c.RoleEnum, c.PolicyEnum, now));

    private Snapshot Load() => _cache ??= new Snapshot(
        _site.Get(), _site.LoadSchedule(), _devices.Cameras(), _devices.Devices(),
        _site.GetSetting("r0.allow_raw_motion", false), _calibration.CalibratedCameras(), _zones.DoorRules(), _zones.Slots());

    private sealed record Snapshot(
        SiteStore.SiteRow Site, ShopSchedule Schedule, IReadOnlyList<DeviceStore.CameraRow> Cameras,
        IReadOnlyList<DeviceStore.DeviceRow> Devices, bool AllowRawMotion, ISet<string> Calibrated,
        IReadOnlyList<Core.Parking.DoorRule> DoorRules, IReadOnlyList<ZoneDto> SlotZones);
}
