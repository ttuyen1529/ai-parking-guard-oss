namespace Apg.Core.Parking;

/// <summary>Một lần quan sát ô (docs/tech/03 mục 3.4).</summary>
public enum SlotEvidence
{
    /// <summary>"+": có xe máy/xe đạp với footprint trong ô (hoặc giao ô &gt; 40%).</summary>
    Vehicle,
    /// <summary>"-": không có xe, ô nhìn thấy được.</summary>
    Empty,
    /// <summary>"?": ô bị che &gt; 50% hoặc khung tối/mờ/nhiễu.</summary>
    Occluded,
}

public enum SlotState
{
    Unknown,
    Empty,
    Occupied,
    /// <summary>Có vẻ trống nhưng chưa đủ 8 s để chắc (che tạm, xê dịch).</summary>
    Vacating,
}

/// <param name="VehicleStillS">Xe trong ô đã đứng yên (v &lt; 0,2 m/s) bao lâu; null nếu không có xe.</param>
public sealed record SlotObservation(string SlotId, DateTimeOffset Ts, SlotEvidence Evidence, double? VehicleStillS = null);

public sealed record SlotChange(string SlotId, SlotState From, SlotState To, DateTimeOffset At);

/// <summary>
/// Trạng thái một ô với trễ chống nhiễu (hysteresis) theo sơ đồ ở docs/tech/03 mục 3.4. Hàm thuần theo thời điểm của quan sát.
/// Ô trống không phải là lượt rời: việc xác nhận rời do <see cref="DepartureDetector"/>.
/// </summary>
public sealed class SlotTracker
{
    private readonly Queue<SlotObservation> _window = new();
    private DateTimeOffset? _occludedSince;
    private DateTimeOffset? _lastVehicle;
    private int _consecutiveEmpty;

    public SlotTracker(string slotId) => SlotId = slotId;

    public string SlotId { get; }

    public SlotState State { get; private set; } = SlotState.Unknown;

    public DateTimeOffset? Since { get; private set; }

    public static TimeSpan Window { get; } = TimeSpan.FromSeconds(10);

    public SlotChange? Observe(SlotObservation o)
    {
        ArgumentNullException.ThrowIfNull(o);
        _window.Enqueue(o);
        while (_window.Count > 8 || (_window.Count > 0 && o.Ts - _window.Peek().Ts > Window))
        {
            _window.Dequeue();
        }

        if (o.Evidence == SlotEvidence.Vehicle)
        {
            _lastVehicle = o.Ts;
            _consecutiveEmpty = 0;
        }
        else if (o.Evidence == SlotEvidence.Empty)
        {
            _consecutiveEmpty++;
        }

        _occludedSince = o.Evidence == SlotEvidence.Occluded ? _occludedSince ?? o.Ts : null;

        var plus = _window.Count(x => x.Evidence == SlotEvidence.Vehicle);
        var minus = _window.Count(x => x.Evidence == SlotEvidence.Empty);
        var still = o.VehicleStillS ?? 0;

        SlotState? next = State switch
        {
            SlotState.Unknown when plus >= 5 => SlotState.Occupied,
            SlotState.Unknown when minus >= 6 => SlotState.Empty,
            SlotState.Empty when plus >= 5 && still >= 5 => SlotState.Occupied,
            SlotState.Occupied when _consecutiveEmpty >= 4 => SlotState.Vacating,
            SlotState.Vacating when o.Evidence == SlotEvidence.Vehicle => SlotState.Occupied,
            _ => null,
        };

        next ??= Tick(o.Ts);
        return Transition(next, o.Ts);
    }

    /// <summary>Chuyển trạng thái theo thời gian khi không có quan sát mới (gọi định kỳ).</summary>
    public SlotChange? Advance(DateTimeOffset now) => Transition(Tick(now), now);

    private SlotState? Tick(DateTimeOffset now)
    {
        if (State == SlotState.Vacating && (_lastVehicle is null || now - _lastVehicle >= TimeSpan.FromSeconds(8)))
        {
            return SlotState.Empty;
        }

        if (State is SlotState.Occupied or SlotState.Empty && _occludedSince is { } since && now - since > TimeSpan.FromSeconds(20))
        {
            return SlotState.Unknown;
        }

        return null;
    }

    private SlotChange? Transition(SlotState? next, DateTimeOffset at)
    {
        if (next is not { } n || n == State)
        {
            return null;
        }

        var change = new SlotChange(SlotId, State, n, at);
        State = n;
        Since = at;
        if (n == SlotState.Unknown)
        {
            _window.Clear();
        }

        return change;
    }
}
