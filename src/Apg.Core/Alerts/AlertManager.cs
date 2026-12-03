namespace Apg.Core.Alerts;

/// <summary>
/// Gộp trùng, cấp độ và vòng đời cảnh báo (docs/tech/04 mục 4.6, 4.7):
/// <list type="bullet">
/// <item>Một nguồn (incident/departure) sinh tối đa 1 cảnh báo; mức tăng sau đó chỉ nâng cấp, không tạo mới, không hạ.</item>
/// <item>Chuông quầy tối đa 1 lần mỗi 10 s; âm bị giữ lại phát ở lần <see cref="Tick"/> kế tiếp được phép.</item>
/// <item>Chưa phản hồi sau 30 s thì nhắc chuông 1 lần; sau 2 phút chuyển <see cref="AlertStatus.Unacknowledged"/> và nằm lại ở quầy.
/// Không bao giờ tự leo thang ra loa ngoài.</item>
/// <item>Shadow: vẫn tạo bản ghi, không phát âm, không gửi kênh.</item>
/// </list>
/// Hàm thuần theo thời điểm truyền vào; không an toàn đa luồng.
/// </summary>
public sealed class AlertManager
{
    private readonly Func<string> _newId;
    private readonly Dictionary<string, Alert> _alerts = new(StringComparer.Ordinal);
    private readonly Dictionary<(AlertSourceType, string), string> _bySource = [];
    private DateTimeOffset? _lastRing;
    private PlaySound? _pending;

    public AlertManager(Func<string>? newId = null) => _newId = newId ?? (() => Guid.CreateVersion7().ToString("n"));

    public TimeSpan RingInterval { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan ReminderAfter { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan UnacknowledgedAfter { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Cảnh báo chưa resolved, mới nhất trước (cho <c>CounterState.alerts</c>).</summary>
    public IReadOnlyList<Alert> Open =>
        [.. _alerts.Values.Where(a => a.Status != AlertStatus.Resolved).OrderByDescending(a => a.CreatedAt)];

    public Alert? Get(string id) => _alerts.GetValueOrDefault(id);

    /// <summary>Nạp lại cảnh báo chưa resolved từ DB khi dịch vụ khởi động lại. Không phát âm lại.</summary>
    public void Restore(IEnumerable<Alert> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        foreach (var a in alerts.Where(a => a.Status != AlertStatus.Resolved))
        {
            // Đã qua thời gian nhắc: không nhắc lại sau khởi động.
            _alerts[a.Id] = a with { Reminders = Math.Max(a.Reminders, 1) };
            if (a.SourceId is not null)
            {
                _bySource[(a.SourceType, a.SourceId)] = a.Id;
            }
        }
    }

    public IReadOnlyList<AlertEffect> Raise(AlertRequest req, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(req);
        var effects = new List<AlertEffect>();

        if (req.SourceId is not null && _bySource.TryGetValue((req.SourceType, req.SourceId), out var existingId)
            && _alerts[existingId] is { Status: not AlertStatus.Resolved } existing)
        {
            if (req.Level <= existing.Level || existing.Level == AlertLevel.System)
            {
                return effects;
            }

            // Nâng cấp: mở lại vòng nhắc như cảnh báo mới nếu chưa ai nhận.
            var upgraded = existing with
            {
                Level = req.Level,
                Title = req.Title,
                UpdatedAt = now,
                Status = existing.Status == AlertStatus.Unacknowledged ? AlertStatus.Active : existing.Status,
            };
            _alerts[upgraded.Id] = upgraded;
            effects.Add(new AlertUpdated(upgraded));
            Ring(upgraded, repeat: false, now, effects);
            return effects;
        }

        var alert = new Alert(_newId(), req.SourceType, req.SourceId, req.Level, req.Code, req.Title,
            AlertStatus.Active, req.Shadow, req.CameraId, now, now);
        _alerts[alert.Id] = alert;
        if (req.SourceId is not null)
        {
            _bySource[(req.SourceType, req.SourceId)] = alert.Id;
        }

        effects.Add(new AlertCreated(alert));
        Ring(alert, repeat: false, now, effects);
        return effects;
    }

    /// <summary>Nhân viên bấm "Đang kiểm tra".</summary>
    public IReadOnlyList<AlertEffect> Acknowledge(string id, DateTimeOffset now)
    {
        if (!_alerts.TryGetValue(id, out var a) || a.Status is AlertStatus.Acknowledged or AlertStatus.Resolved)
        {
            return [];
        }

        var acked = a with { Status = AlertStatus.Acknowledged, AcknowledgedAt = now, UpdatedAt = now };
        _alerts[id] = acked;
        if (string.Equals(_pending?.AlertId, id, StringComparison.Ordinal))
        {
            _pending = null;
        }

        return [new AlertUpdated(acked)];
    }

    /// <summary>Chọn kết quả; được cả khi đang active, acknowledged hay unacknowledged (phản hồi muộn).</summary>
    public IReadOnlyList<AlertEffect> Resolve(string id, Resolution resolution, string? by, DateTimeOffset now)
    {
        if (!_alerts.TryGetValue(id, out var a) || a.Status == AlertStatus.Resolved)
        {
            return [];
        }

        var resolved = a with
        {
            Status = AlertStatus.Resolved,
            Resolution = resolution,
            ResolvedBy = by,
            ResolvedAt = now,
            AcknowledgedAt = a.AcknowledgedAt ?? now,
            UpdatedAt = now,
        };
        _alerts[id] = resolved;
        if (string.Equals(_pending?.AlertId, id, StringComparison.Ordinal))
        {
            _pending = null;
        }

        return [new AlertUpdated(resolved)];
    }

    /// <summary>Gọi định kỳ (khoảng 1 s): phát âm bị giữ, nhắc lại, chuyển unacknowledged.</summary>
    public IReadOnlyList<AlertEffect> Tick(DateTimeOffset now)
    {
        var effects = new List<AlertEffect>();

        if (_pending is { } p && CanRing(now))
        {
            _pending = null;
            _lastRing = now;
            effects.Add(p);
        }

        foreach (var a in _alerts.Values.Where(a => a.Status == AlertStatus.Active).ToList())
        {
            var age = now - a.CreatedAt;
            if (age >= UnacknowledgedAfter)
            {
                var un = a with { Status = AlertStatus.Unacknowledged, UpdatedAt = now };
                _alerts[a.Id] = un;
                effects.Add(new AlertUpdated(un));
            }
            else if (age >= ReminderAfter && a.Reminders == 0)
            {
                var reminded = a with { Reminders = 1 };
                _alerts[a.Id] = reminded;
                Ring(reminded, repeat: true, now, effects);
            }
        }

        return effects;
    }

    private void Ring(Alert a, bool repeat, DateTimeOffset now, List<AlertEffect> effects)
    {
        if (a.Shadow)
        {
            return;
        }

        var sound = a.Level switch
        {
            AlertLevel.Notice => Sound.Notice,
            AlertLevel.System => Sound.SystemError,
            _ => Sound.Alert,
        };

        // Thông báo mềm chỉ "ting" một lần, không nhắc lại.
        if (repeat && a.Level == AlertLevel.Notice)
        {
            return;
        }

        var play = new PlaySound(sound, a.Id, repeat);
        if (CanRing(now))
        {
            _lastRing = now;
            effects.Add(play);
        }
        else if (_pending is null || Rank(play.Sound) > Rank(_pending.Sound))
        {
            // Nhiều cảnh báo dồn lại: giữ âm mạnh nhất, quầy hiển thị chồng thẻ.
            _pending = play;
        }
    }

    private bool CanRing(DateTimeOffset now) => _lastRing is null || now - _lastRing >= RingInterval;

    private static int Rank(Sound s) => s switch
    {
        Sound.Notice => 0,
        Sound.SystemError => 1,
        _ => 2,
    };
}
