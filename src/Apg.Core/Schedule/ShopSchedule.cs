namespace Apg.Core.Schedule;

/// <summary>Khung giờ mở cửa trong tuần. <c>Close &lt;= Open</c> nghĩa là qua đêm sang hôm sau.</summary>
/// <param name="Weekday">Theo bảng <c>schedule_rule</c>: 0 = Thứ Hai ... 6 = Chủ Nhật.</param>
public sealed record WeeklyWindow(int Weekday, TimeOnly Open, TimeOnly Close);

public enum DayOverrideKind
{
    /// <summary>Đóng cả ngày (lễ, nghỉ).</summary>
    Closed,
    /// <summary>Giờ riêng cho ngày đó, ví dụ "đóng cửa sớm hôm nay".</summary>
    Custom,
}

/// <summary>Một dòng của bảng <c>schedule_exception</c>.</summary>
public sealed record DayOverride(DateOnly Date, DayOverrideKind Kind, TimeOnly? Open = null, TimeOnly? Close = null);

/// <summary>
/// Lịch mở cửa của quán (docs/tech/04 mục 4.2, bảng <c>schedule_rule</c>/<c>schedule_exception</c>).
/// Ngoài khung mở cửa = "ngoài giờ". Hàm thuần: thời điểm luôn được truyền vào.
/// </summary>
public sealed class ShopSchedule
{
    /// <summary>Giờ Việt Nam cố định UTC+7, không có giờ mùa hè. Không phụ thuộc dữ liệu múi giờ của máy (chạy InvariantGlobalization).</summary>
    public static readonly TimeZoneInfo VietnamTime =
        TimeZoneInfo.CreateCustomTimeZone("Asia/Ho_Chi_Minh", TimeSpan.FromHours(7), "Giờ Việt Nam", "ICT");

    private readonly ILookup<int, WeeklyWindow> _weekly;
    private readonly Dictionary<DateOnly, DayOverride> _exceptions;

    public ShopSchedule(IEnumerable<WeeklyWindow> weekly, IEnumerable<DayOverride>? exceptions = null, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(weekly);
        _weekly = weekly.ToLookup(w => w.Weekday);
        _exceptions = (exceptions ?? []).ToDictionary(e => e.Date);
        Zone = zone ?? VietnamTime;
    }

    public TimeZoneInfo Zone { get; }

    /// <summary>Quán đang trong giờ mở cửa?</summary>
    public bool IsOpen(DateTimeOffset t)
    {
        var local = TimeZoneInfo.ConvertTime(t, Zone);
        var date = DateOnly.FromDateTime(local.DateTime);
        var time = TimeOnly.FromDateTime(local.DateTime);

        foreach (var (open, close) in WindowsFor(date))
        {
            if (close > open ? time >= open && time < close : time >= open)
            {
                return true;
            }
        }

        // Phần qua đêm của khung bắt đầu từ hôm qua.
        foreach (var (open, close) in WindowsFor(date.AddDays(-1)))
        {
            if (close <= open && time < close)
            {
                return true;
            }
        }

        return false;
    }

    public bool IsAfterHours(DateTimeOffset t) => !IsOpen(t);

    /// <summary>Mọi mốc mở/đóng cửa (theo giờ tuyệt đối) trong khoảng [from, from + days].</summary>
    public IEnumerable<DateTimeOffset> Boundaries(DateTimeOffset from, int days = 8)
    {
        var start = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, Zone).DateTime).AddDays(-1);
        for (var d = 0; d <= days + 1; d++)
        {
            var date = start.AddDays(d);
            foreach (var (open, close) in WindowsFor(date))
            {
                yield return At(date, open);
                yield return At(close > open ? date : date.AddDays(1), close);
            }
        }
    }

    /// <summary>Khung giờ của một ngày, đã áp ngoại lệ.</summary>
    public IEnumerable<(TimeOnly Open, TimeOnly Close)> WindowsFor(DateOnly date)
    {
        if (_exceptions.TryGetValue(date, out var ex))
        {
            if (ex.Kind == DayOverrideKind.Custom && ex.Open is { } o && ex.Close is { } c)
            {
                yield return (o, c);
            }

            yield break;
        }

        var weekday = ((int)date.DayOfWeek + 6) % 7; // .NET: Chủ Nhật = 0 → bảng: Thứ Hai = 0
        foreach (var w in _weekly[weekday])
        {
            yield return (w.Open, w.Close);
        }
    }

    private DateTimeOffset At(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local));
    }
}
