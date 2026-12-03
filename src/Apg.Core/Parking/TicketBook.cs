using Apg.Core.Alerts;
using Apg.Core.Geometry;

namespace Apg.Core.Parking;

public enum TicketState
{
    Parked,
    Moving,
    Lost,
    Departed,
    Flagged,
    Closed,
}

public enum CloseReason
{
    LeftNormal,
    LeftFlagged,
    LostTimeout,
    DayEnd,
    Manual,
}

/// <summary>Vé xe ảo (bảng ticket). <see cref="DisplayNo"/> 1..999 quay vòng, đặt lại mỗi ngày.</summary>
public sealed record Ticket(
    string Id,
    int DisplayNo,
    string CameraId,
    string? SlotId,
    TicketState State,
    bool OwnerKnown,
    DateTimeOffset OpenedAt,
    Pt Position,
    DateTimeOffset? LostAt = null,
    DateTimeOffset? ClosedAt = null,
    CloseReason? CloseReason = null,
    DepartureScore? Score = null)
{
    public double DwellMin(DateTimeOffset now) => (now - OpenedAt).TotalMinutes;
}

public abstract record TicketChange(Ticket Ticket);

public sealed record TicketOpened(Ticket Ticket) : TicketChange(Ticket);

public sealed record TicketUpdated(Ticket Ticket) : TicketChange(Ticket);

public sealed record TicketClosed(Ticket Ticket) : TicketChange(Ticket);

/// <summary>
/// Máy trạng thái vé xe (docs/tech/04 mục 4.4): mở khi ô sang "có xe" ổn định, mất dấu khi ô trống mà không có lượt rời
/// (60 s → lost), lượt rời được chấm điểm rồi đóng im lặng hoặc gắn cờ. Không an toàn đa luồng.
/// </summary>
public sealed class TicketBook(Func<string> newId)
{
    private readonly Dictionary<string, Ticket> _open = new(StringComparer.Ordinal);
    private int _nextNo = 1;
    private DateOnly? _day;

    public TimeSpan LostAfter { get; init; } = TimeSpan.FromSeconds(60);

    public double ReappearRadiusM { get; init; } = 2;

    /// <summary>
    /// Chế độ xếp xe (TUY-123, docs/tech/04 mục 4.4): nhân viên dắt xe sang chỗ khác trong bãi. Khi bật, xe xuất hiện lại trong
    /// <see cref="StaffReappearRadiusM"/> nhận lại vé cũ (không mở vé mới), và đồng hồ "lost" của vé đang chờ dừng lại
    /// (đếm lại từ đầu khi tắt). ParkingPipeline cập nhật theo <c>StaffMode</c>.
    /// </summary>
    public bool StaffMode { get; set; }

    public double StaffReappearRadiusM { get; init; } = 15;

    public IReadOnlyCollection<Ticket> Open => _open.Values;

    public int NextDisplayNo => _nextNo;

    /// <summary>Tiếp tục đánh số trong ngày làm việc của <paramref name="at"/> (apg-edge gửi khi khởi động lại apg-vision để số không trùng).</summary>
    public void ResumeNumbering(int nextNo, DateTimeOffset at)
    {
        _day = BusinessDay(at);
        _nextNo = nextNo is >= 1 and <= 999 ? nextNo : 1;
    }

    /// <summary>Ô sang Occupied: mở vé mới nếu ô chưa có vé, hoặc nhận lại vé "lost" gần đó (≤ 2 m).</summary>
    public TicketChange? OnSlotOccupied(string cameraId, string slotId, Pt position, DateTimeOffset at, bool ownerKnown)
    {
        if (_open.Values.Any(t => string.Equals(t.SlotId, slotId, StringComparison.Ordinal) && t.State is TicketState.Parked or TicketState.Moving))
        {
            return null;
        }

        // Xe vừa rời ô (đang chờ lượt rời) hoặc đã mất dấu mà xuất hiện lại trong 2 m: đó là xe bị xếp lại, giữ vé cũ.
        var radius = StaffMode ? StaffReappearRadiusM : ReappearRadiusM;
        var lost = _open.Values.Where(t => t.State is TicketState.Lost or TicketState.Moving && Dist(t.Position, position) <= radius)
            .OrderBy(t => Dist(t.Position, position)).FirstOrDefault();
        if (lost is not null)
        {
            var back = lost with { State = TicketState.Parked, SlotId = slotId, Position = position, LostAt = null };
            _open[back.Id] = back;
            return new TicketUpdated(back);
        }

        RollDay(at);
        var t = new Ticket(newId(), _nextNo, cameraId, slotId, TicketState.Parked, ownerKnown, at, position);
        _nextNo = _nextNo >= 999 ? 1 : _nextNo + 1;
        _open[t.Id] = t;
        return new TicketOpened(t);
    }

    /// <summary>Kết quả gán chủ (TUY-120): vé không gán được chủ thì R1 tính <c>owner_unknown</c>.</summary>
    public TicketUpdated? SetOwnerKnown(string ticketId, bool known)
    {
        if (!_open.TryGetValue(ticketId, out var t) || t.OwnerKnown == known)
        {
            return null;
        }

        var u = t with { OwnerKnown = known };
        _open[ticketId] = u;
        return new TicketUpdated(u);
    }

    /// <summary>
    /// Cùng một xe (cùng track) được dắt sang ô khác: chuyển vé sang ô mới, giữ số phiếu và giờ đỗ
    /// (nhân viên xếp xe, khách tự xê dịch).
    /// </summary>
    public TicketUpdated? Relocate(string ticketId, string slotId, Pt position)
    {
        if (!_open.TryGetValue(ticketId, out var t) || t.State is TicketState.Flagged or TicketState.Departed)
        {
            return null;
        }

        var moved = t with { SlotId = slotId, Position = position, State = TicketState.Parked, LostAt = null };
        _open[ticketId] = moved;
        return new TicketUpdated(moved);
    }

    /// <summary>Ô trống: vé của ô đó chờ lượt rời; quá <see cref="LostAfter"/> mà không có thì sang lost (không cảnh báo).</summary>
    public TicketChange? OnSlotVacated(string slotId, DateTimeOffset at)
    {
        var t = _open.Values.FirstOrDefault(x => string.Equals(x.SlotId, slotId, StringComparison.Ordinal) && x.State is TicketState.Parked or TicketState.Moving);
        if (t is null)
        {
            return null;
        }

        var moving = t with { State = TicketState.Moving, LostAt = at };
        _open[t.Id] = moving;
        return new TicketUpdated(moving);
    }

    /// <summary>Lượt rời đã xác nhận cho vé: chấm điểm xong thì đóng (im lặng) hoặc gắn cờ chờ phản hồi.</summary>
    public TicketChange OnDeparture(string ticketId, DepartureScore score, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(score);
        var t = _open[ticketId];
        if (score.Decision == DepartureDecision.Silent)
        {
            _open.Remove(ticketId);
            return new TicketClosed(t with { State = TicketState.Closed, ClosedAt = at, CloseReason = Parking.CloseReason.LeftNormal, Score = score });
        }

        var flagged = t with { State = TicketState.Flagged, Score = score };
        _open[ticketId] = flagged;
        return new TicketUpdated(flagged);
    }

    /// <summary>Nhân viên phản hồi cảnh báo của vé đã gắn cờ.</summary>
    public TicketClosed? Resolve(string ticketId, DateTimeOffset at)
    {
        if (!_open.Remove(ticketId, out var t))
        {
            return null;
        }

        return new TicketClosed(t with { State = TicketState.Closed, ClosedAt = at, CloseReason = Parking.CloseReason.LeftFlagged });
    }

    /// <summary>Gọi định kỳ: vé chờ lượt rời quá hạn thành lost; sang ngày mới (04:00 giờ quán) thì đóng vé lost.</summary>
    public IReadOnlyList<TicketChange> Tick(DateTimeOffset now)
    {
        var changes = new List<TicketChange>();
        foreach (var t in _open.Values.ToList())
        {
            if (StaffMode && t.State == TicketState.Moving)
            {
                _open[t.Id] = t with { LostAt = now }; // đang xếp xe: chưa tính mất dấu
            }
            else if (t.State == TicketState.Moving && t.LostAt is { } since && now - since >= LostAfter)
            {
                var lost = t with { State = TicketState.Lost };
                _open[t.Id] = lost;
                changes.Add(new TicketUpdated(lost));
            }
        }

        if (_day is { } d && BusinessDay(now) != d)
        {
            foreach (var t in _open.Values.Where(x => x.State == TicketState.Lost).ToList())
            {
                _open.Remove(t.Id);
                changes.Add(new TicketClosed(t with { State = TicketState.Closed, ClosedAt = now, CloseReason = Parking.CloseReason.DayEnd }));
            }
        }

        RollDay(now);
        return changes;
    }

    /// <summary>Vé mà một track xe vừa rời có thể thuộc về: vé đang chờ trong bán kính 2 m vị trí đầu của track.</summary>
    public Ticket? Match(Pt trackStart) =>
        _open.Values.Where(t => t.State is TicketState.Parked or TicketState.Moving or TicketState.Lost)
            .Select(t => (t, d: Dist(t.Position, trackStart)))
            .Where(x => x.d <= ReappearRadiusM)
            .OrderBy(x => x.d)
            .Select(x => x.t)
            .FirstOrDefault();

    private void RollDay(DateTimeOffset at)
    {
        var d = BusinessDay(at);
        if (_day != d)
        {
            _day = d;
            _nextNo = 1;
        }
    }

    /// <summary>Ngày làm việc của quán đổi lúc 04:00 (theo múi giờ trong <paramref name="at"/>).</summary>
    private static DateOnly BusinessDay(DateTimeOffset at) => DateOnly.FromDateTime(at.AddHours(-4).DateTime);

    private static double Dist(Pt a, Pt b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}

/// <summary>Chuyển lượt rời đã chấm điểm thành yêu cầu cảnh báo (nguồn departure, gộp theo departure_id).</summary>
public static class DepartureAlertBridge
{
    public const string Code = "departure_suspicious";

    public static AlertRequest? ToAlert(string departureId, Ticket ticket, DepartureScore score, string? cameraId, bool shadow)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentNullException.ThrowIfNull(score);
        var level = score.Decision switch
        {
            DepartureDecision.Notice => AlertLevel.Notice,
            DepartureDecision.Alert => AlertLevel.Alert,
            DepartureDecision.Critical => AlertLevel.Critical,
            _ => (AlertLevel?)null,
        };
        if (level is null)
        {
            return null;
        }

        var no = ticket.DisplayNo.ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
        var why = score.Reasons.Any(r => string.Equals(r.Code, "R1.taker_mismatch", StringComparison.Ordinal))
            ? "người dắt xe không giống người đã đến"
            : score.Reasons.Any(r => string.Equals(r.Code, "R8.no_door_exit", StringComparison.Ordinal))
                ? "không thấy ai từ trong quán đi ra"
                : "cần kiểm tra";
        var title = level == AlertLevel.Notice ? $"Xe {no} vừa rời đi, xem nhanh" : $"Kiểm tra xe {no}: {why}";
        return new AlertRequest(AlertSourceType.Departure, departureId, level.Value, Code, title, cameraId, shadow);
    }
}
