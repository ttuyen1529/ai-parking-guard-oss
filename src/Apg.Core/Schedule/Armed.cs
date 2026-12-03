namespace Apg.Core.Schedule;

public enum CameraRole
{
    Parking,
    Entrance,
    Door,
    Indoor,
    Other,
}

public enum ArmedPolicy
{
    Schedule,
    Always,
    Never,
}

/// <summary>Các công tắc ở cấp quán ảnh hưởng tới giám sát (bảng <c>site</c>).</summary>
public sealed record SiteMonitoring(
    bool MonitoringEnabled = true,
    DateTimeOffset? PauseUntil = null,
    DateTimeOffset? UnattendedUntil = null);

/// <summary>
/// Tính trạng thái <c>armed</c> của một camera (docs/tech/04 mục 4.2):
/// <code>
/// armed = monitoring_enabled && !paused
///      && (after_hours(t) || unattended_until > t)
///      && role in {parking, entrance}
/// </code>
/// <c>armed_policy</c> của camera ghi đè phần lịch (always/never).
/// </summary>
public static class Armed
{
    public static bool IsArmed(ShopSchedule schedule, SiteMonitoring site, CameraRole role, ArmedPolicy policy, DateTimeOffset t)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(site);

        if (!site.MonitoringEnabled || site.PauseUntil > t || policy == ArmedPolicy.Never)
        {
            return false;
        }

        if (role is not (CameraRole.Parking or CameraRole.Entrance))
        {
            return false;
        }

        return policy == ArmedPolicy.Always || schedule.IsAfterHours(t) || site.UnattendedUntil > t;
    }

    /// <summary>Lần đổi trạng thái armed kế tiếp trong 8 ngày tới (cho <c>Site.next_change_at</c>), hoặc null.</summary>
    public static DateTimeOffset? NextChange(ShopSchedule schedule, SiteMonitoring site, CameraRole role, ArmedPolicy policy, DateTimeOffset t)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(site);
        var now = IsArmed(schedule, site, role, policy, t);

        var candidates = schedule.Boundaries(t)
            .Append(site.PauseUntil ?? t)
            .Append(site.UnattendedUntil ?? t)
            .Where(b => b > t)
            .Distinct()
            .Order();

        foreach (var b in candidates)
        {
            if (IsArmed(schedule, site, role, policy, b) != now)
            {
                return b;
            }
        }

        return null;
    }
}
