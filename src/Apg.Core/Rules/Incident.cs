using Apg.Core.Events;

namespace Apg.Core.Rules;

public enum IncidentSeverity
{
    Medium,
    High,
}

public enum IncidentCloseReason
{
    Timeout,
    UserResolved,
}

/// <summary>Sự cố vùng (bảng <c>incident</c>): R0 ở MVP-0; R3/R4/R7 về sau.</summary>
public sealed record Incident(
    string Id,
    string Rule,
    string CameraId,
    string? RuleId,
    IncidentSeverity Severity,
    EventTarget Target,
    DateTimeOffset OpenedAt,
    DateTimeOffset LastEventAt,
    int EventCount,
    DateTimeOffset? ClosedAt = null,
    IncidentCloseReason? CloseReason = null);

/// <summary>Camera mà một sự kiện đầu ghi thuộc về, kèm trạng thái lúc nhận.</summary>
/// <param name="AllowRawMotion">Người cài cho phép dùng motion thô khi đầu ghi không có lọc thông minh.</param>
/// <param name="Targets">Bộ lọc đối tượng của quán; mặc định nhận cả người, xe và không rõ.</param>
public sealed record CameraContext(
    string CameraId,
    string Name,
    bool Armed,
    bool AllowRawMotion = false,
    IReadOnlySet<EventTarget>? Targets = null);

public abstract record IncidentChange(Incident Incident);

public sealed record IncidentOpened(Incident Incident) : IncidentChange(Incident);

/// <summary>Gộp thêm sự kiện; <paramref name="Upgraded"/> khi mức tăng từ medium lên high.</summary>
public sealed record IncidentUpdated(Incident Incident, bool Upgraded) : IncidentChange(Incident);

public sealed record IncidentClosed(Incident Incident) : IncidentChange(Incident);

/// <summary>Yêu cầu lấy ảnh chụp kênh của camera, ngay hoặc sau một khoảng (R0 lấy lúc nhận và +2 s).</summary>
public sealed record SnapshotRequest(string IncidentId, string CameraId, TimeSpan Delay);
