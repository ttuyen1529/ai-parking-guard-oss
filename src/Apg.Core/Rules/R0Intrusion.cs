using Apg.Core.Events;

namespace Apg.Core.Rules;

/// <summary>
/// R0: xâm nhập vùng để xe ngoài giờ hoặc khi quán vắng (docs/tech/04 mục 4.3).
/// <list type="number">
/// <item>Chỉ xét camera đang armed, sự kiện Start/Pulse loại intrusion, line_cross, region_enter (motion nếu được phép).</item>
/// <item>Chống dội: cùng camera + rule_id trong 20 s thì gộp vào incident đang mở.</item>
/// <item>Motion thô cần ≥ 2 sự kiện trong 10 s mới tạo incident.</item>
/// <item>Mức high cho sự kiện phân tích (vùng/vạch, có hoặc không có lọc người/xe); medium cho motion thô.</item>
/// <item>Tự đóng sau 2 phút không có sự kiện mới.</item>
/// </list>
/// Không an toàn đa luồng; edge gọi từ một vòng xử lý duy nhất. Thời điểm lấy từ <see cref="NvrEvent.TsReceived"/>
/// và tham số <c>now</c>, không đọc đồng hồ, để chạy lại được (mục 4.8).
/// </summary>
public sealed class R0Intrusion
{
    public const string RuleName = "R0";

    private static readonly IReadOnlySet<EventTarget> AllTargets =
        new HashSet<EventTarget> { EventTarget.Human, EventTarget.Vehicle, EventTarget.Unknown };

    private readonly Func<string> _newId;
    private readonly Dictionary<(string Camera, string? RuleId), Incident> _open = [];
    private readonly Dictionary<string, Queue<DateTimeOffset>> _motion = new(StringComparer.Ordinal);

    public R0Intrusion(Func<string>? newId = null) => _newId = newId ?? (() => Guid.CreateVersion7().ToString("n"));

    public TimeSpan Debounce { get; init; } = TimeSpan.FromSeconds(20);

    public TimeSpan MotionWindow { get; init; } = TimeSpan.FromSeconds(10);

    public int MotionMinEvents { get; init; } = 2;

    public TimeSpan AutoClose { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan SecondSnapshotDelay { get; init; } = TimeSpan.FromSeconds(2);

    public IReadOnlyCollection<Incident> OpenIncidents => _open.Values;

    public R0Result Handle(NvrEvent ev, CameraContext camera)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(camera);

        if (!camera.Armed || ev.State == EventState.Stop || !(camera.Targets ?? AllTargets).Contains(ev.Target))
        {
            return R0Result.None;
        }

        var isMotion = ev.Kind == NvrEventKind.Motion;
        if (isMotion && !camera.AllowRawMotion)
        {
            return R0Result.None;
        }

        if (!isMotion && ev.Kind is not (NvrEventKind.Intrusion or NvrEventKind.LineCross or NvrEventKind.RegionEnter))
        {
            return R0Result.None;
        }

        var t = ev.TsReceived;
        // Motion thô: gộp theo camera, không theo rule_id (đầu ghi không có vùng cho motion).
        var key = (camera.CameraId, isMotion ? null : ev.RuleId);
        var severity = isMotion ? IncidentSeverity.Medium : IncidentSeverity.High;

        if (_open.TryGetValue(key, out var current) && t - current.LastEventAt <= Debounce)
        {
            var upgraded = severity > current.Severity;
            var merged = current with
            {
                LastEventAt = t,
                EventCount = current.EventCount + 1,
                Severity = upgraded ? severity : current.Severity,
                Target = current.Target == EventTarget.Unknown ? ev.Target : current.Target,
            };
            _open[key] = merged;
            return new R0Result([new IncidentUpdated(merged, upgraded)], []);
        }

        if (isMotion && !MotionConfirmed(camera.CameraId, t))
        {
            return R0Result.None;
        }

        var incident = new Incident(_newId(), RuleName, camera.CameraId, key.Item2, severity, ev.Target, t, t, 1);
        _open[key] = incident;
        return new R0Result(
            [new IncidentOpened(incident)],
            [new SnapshotRequest(incident.Id, camera.CameraId, TimeSpan.Zero),
             new SnapshotRequest(incident.Id, camera.CameraId, SecondSnapshotDelay)]);
    }

    /// <summary>Đóng incident đã im quá <see cref="AutoClose"/>. Gọi định kỳ.</summary>
    public IReadOnlyList<IncidentClosed> Sweep(DateTimeOffset now)
    {
        var closed = new List<IncidentClosed>();
        foreach (var (key, inc) in _open.ToList())
        {
            if (now - inc.LastEventAt >= AutoClose)
            {
                _open.Remove(key);
                closed.Add(new IncidentClosed(inc with { ClosedAt = now, CloseReason = IncidentCloseReason.Timeout }));
            }
        }

        foreach (var q in _motion.Values)
        {
            while (q.Count > 0 && now - q.Peek() > MotionWindow)
            {
                q.Dequeue();
            }
        }

        return closed;
    }

    /// <summary>Người dùng phản hồi cảnh báo thì đóng incident nguồn.</summary>
    public IncidentClosed? Close(string incidentId, DateTimeOffset now)
    {
        foreach (var (key, inc) in _open)
        {
            if (string.Equals(inc.Id, incidentId, StringComparison.Ordinal))
            {
                _open.Remove(key);
                return new IncidentClosed(inc with { ClosedAt = now, CloseReason = IncidentCloseReason.UserResolved });
            }
        }

        return null;
    }

    private bool MotionConfirmed(string cameraId, DateTimeOffset t)
    {
        if (!_motion.TryGetValue(cameraId, out var q))
        {
            _motion[cameraId] = q = new Queue<DateTimeOffset>();
        }

        q.Enqueue(t);
        while (q.Count > 0 && t - q.Peek() > MotionWindow)
        {
            q.Dequeue();
        }

        if (q.Count >= MotionMinEvents)
        {
            q.Clear();
            return true;
        }

        return false;
    }
}

public sealed record R0Result(IReadOnlyList<IncidentChange> Changes, IReadOnlyList<SnapshotRequest> Snapshots)
{
    public static readonly R0Result None = new([], []);
}
