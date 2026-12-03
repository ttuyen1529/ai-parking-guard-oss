using Apg.Core.Events;
using Apg.Core.Geometry;

namespace Apg.Core.Parking;

/// <summary>Một người ra khỏi quán qua cửa (bảng door_exit). Không lưu ảnh, chỉ mốc thời gian (thiết kế mục 13.5).</summary>
public sealed record DoorExit(string Id, string CameraId, DateTimeOffset Ts, string Source, string? ConsumedBy = null);

/// <summary>Vạch cửa đã ánh xạ tới quy tắc vượt vạch trên đầu ghi, kèm chiều nào của đầu ghi là "ra".</summary>
/// <param name="OutDirection">Chiều của sự kiện đầu ghi tính là "ra"; <see cref="LineDirection.Both"/> nếu đầu ghi không phân hướng.</param>
public sealed record DoorRule(string CameraId, string NvrRuleId, LineDirection OutDirection);

/// <summary>
/// Đếm người ra cửa cho R8 (docs/tech/03 mục 3.7) và sổ cái "mỗi lần ra giải thích tối đa một lượt rời" (04 mục 4.5):
/// ưu tiên sự kiện <c>line_cross</c> có hướng của đầu ghi; nếu không có thì từ track người vượt vạch cửa theo hướng ra.
/// </summary>
public sealed class DoorExitLedger(Func<string> newId)
{
    private readonly List<DoorExit> _exits = [];
    private readonly Dictionary<string, (Pt Prev, DateTimeOffset Ts)> _personTracks = new(StringComparer.Ordinal);

    /// <summary>Hai sự kiện "ra" của cùng camera cách nhau dưới khoảng này coi là một người (đầu ghi hay bắn lặp).</summary>
    public TimeSpan Debounce { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(90);

    public IReadOnlyList<DoorExit> Exits => _exits;

    /// <summary>Từ sự kiện đầu ghi. Trả về lần ra mới, hoặc null nếu không khớp quy tắc cửa nào.</summary>
    public DoorExit? OnNvrEvent(NvrEvent ev, string cameraId, IReadOnlyList<DoorRule> rules)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(rules);
        if (ev.Kind != NvrEventKind.LineCross || ev.State == EventState.Stop || ev.Target == EventTarget.Vehicle)
        {
            return null;
        }

        var rule = rules.FirstOrDefault(r => string.Equals(r.CameraId, cameraId, StringComparison.Ordinal)
            && string.Equals(r.NvrRuleId, ev.RuleId, StringComparison.Ordinal));
        if (rule is null)
        {
            return null;
        }

        if (rule.OutDirection != LineDirection.Both && ev.Direction is { } d && d != LineDirection.Both && d != rule.OutDirection)
        {
            return null; // người đi vào
        }

        return Add(cameraId, ev.TsReceived, "nvr");
    }

    /// <summary>Lần ra do nơi khác phát hiện (apg-edge gửi sang apg-vision từ sự kiện đầu ghi). Vẫn chống dội như mọi nguồn.</summary>
    public DoorExit? AddExternal(string cameraId, DateTimeOffset ts, string source) => Add(cameraId, ts, source);

    /// <summary>Từ track người ở camera cửa: vượt đoạn vạch cửa theo hướng "ra ngoài" (quy ước vạch như vạch ra của xe).</summary>
    public DoorExit? OnPersonTrack(string cameraId, string trackId, Pt ground, DateTimeOffset ts, ExitLine doorLine)
    {
        ArgumentNullException.ThrowIfNull(doorLine);
        var key = cameraId + "/" + trackId;
        DoorExit? result = null;
        if (_personTracks.TryGetValue(key, out var prev) && doorLine.Crosses(prev.Prev, ground)
            && doorLine.Side(prev.Prev) <= 0 && doorLine.Side(ground) > 0)
        {
            result = Add(cameraId, ts, "tracker");
        }

        _personTracks[key] = (ground, ts);
        return result;
    }

    /// <summary>
    /// R8: lần ra chưa dùng gần nhất trong [firstOut − 90 s, firstOut]. Có thì đánh dấu đã giải thích lượt rời này
    /// (gán tham lam theo thời gian) và trả về số giây trước <paramref name="firstOut"/>; không có thì null.
    /// </summary>
    public double? Consume(DateTimeOffset firstOut, string departureId)
    {
        var idx = _exits.FindLastIndex(e => e.ConsumedBy is null && e.Ts <= firstOut && firstOut - e.Ts <= Window);
        if (idx < 0)
        {
            return null;
        }

        var e = _exits[idx];
        _exits[idx] = e with { ConsumedBy = departureId };
        return (firstOut - e.Ts).TotalSeconds;
    }

    /// <summary>Bỏ lần ra cũ hơn cửa sổ (gọi định kỳ).</summary>
    public void Prune(DateTimeOffset now)
    {
        _exits.RemoveAll(e => now - e.Ts > Window + TimeSpan.FromMinutes(1));
        foreach (var k in _personTracks.Where(kv => now - kv.Value.Ts > TimeSpan.FromSeconds(30)).Select(kv => kv.Key).ToList())
        {
            _personTracks.Remove(k);
        }
    }

    private DoorExit? Add(string cameraId, DateTimeOffset ts, string source)
    {
        if (_exits.Any(x => string.Equals(x.CameraId, cameraId, StringComparison.Ordinal) && (ts - x.Ts).Duration() < Debounce))
        {
            return null;
        }

        var e = new DoorExit(newId(), cameraId, ts, source);
        _exits.Add(e);
        return e;
    }
}
