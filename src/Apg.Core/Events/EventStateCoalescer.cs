namespace Apg.Core.Events;

/// <summary>
/// Gộp bản tin "active" lặp lại (Hikvision gửi khoảng mỗi giây khi sự kiện còn diễn ra) thành
/// một <see cref="EventState.Start"/>, rồi phát <see cref="EventState.Stop"/> khi
/// <see cref="StopAfter"/> trôi qua mà không còn bản tin active (docs/tech/02 mục 2.2).
/// Sự kiện đã có Start/Stop rõ ràng (Dahua) và heartbeat đi thẳng qua.
/// Không an toàn đa luồng: mỗi connector giữ một instance và gọi từ một vòng đọc.
/// </summary>
public sealed class EventStateCoalescer
{
    private readonly TimeProvider _time;
    private readonly Dictionary<Key, NvrEvent> _open = [];

    public EventStateCoalescer(TimeProvider time, TimeSpan? stopAfter = null)
    {
        _time = time;
        StopAfter = stopAfter ?? TimeSpan.FromSeconds(3);
    }

    public TimeSpan StopAfter { get; }

    public int OpenCount => _open.Count;

    /// <summary>
    /// Nhận một sự kiện thô. Quy ước đầu vào: <see cref="EventState.Pulse"/> = "đang active",
    /// <see cref="EventState.Stop"/> = "inactive"; <see cref="EventState.Start"/> đi thẳng qua.
    /// </summary>
    public IReadOnlyList<NvrEvent> Observe(NvrEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        if (ev.Kind == NvrEventKind.Heartbeat || ev.State == EventState.Start)
        {
            return [ev];
        }

        var key = Key.Of(ev);
        if (ev.State == EventState.Stop)
        {
            return _open.Remove(key) ? [ev] : [];
        }

        // Pulse: lần đầu thì mở khoảng, các lần sau chỉ gia hạn.
        var isNew = !_open.ContainsKey(key);
        _open[key] = ev;
        return isNew ? [ev with { State = EventState.Start }] : [];
    }

    /// <summary>Phát Stop cho các khoảng đã im quá <see cref="StopAfter"/>. Gọi định kỳ (khoảng 1 s).</summary>
    public IReadOnlyList<NvrEvent> Sweep()
    {
        if (_open.Count == 0)
        {
            return [];
        }

        var now = _time.GetUtcNow();
        List<NvrEvent>? stopped = null;
        foreach (var (key, last) in _open)
        {
            if (now - last.TsReceived >= StopAfter)
            {
                (stopped ??= []).Add(last with { State = EventState.Stop, TsReceived = now });
            }
        }

        if (stopped is null)
        {
            return [];
        }

        foreach (var ev in stopped)
        {
            _open.Remove(Key.Of(ev));
        }

        return stopped;
    }

    private readonly record struct Key(string DeviceId, int Channel, NvrEventKind Kind, string? RuleId, EventTarget Target)
    {
        public static Key Of(NvrEvent e) => new(e.DeviceId, e.Channel, e.Kind, e.RuleId, e.Target);
    }
}
