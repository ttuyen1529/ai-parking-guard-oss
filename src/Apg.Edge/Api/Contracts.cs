using Apg.Core.Alerts;
using Apg.Core.Schedule;

// Hợp đồng JSON với giao diện (docs/tech/06 mục 6.4). Tên trường snake_case qua ApiJson.
// Các record ở đây là nguồn để sinh contracts/openapi.json (chưa làm).
namespace Apg.Edge.Api;

public enum SiteMode
{
    Full,
    AfterHoursOnly,
    Unsupported,
}

public enum AlertMode
{
    Shadow,
    Live,
}

public enum Role
{
    Owner,
    Staff,
    Installer,
    Tray,
}

public enum ClientKind
{
    Counter,
    Phone,
    Tray,
    Browser,
}

public enum ComponentStatus
{
    Ok,
    Degraded,
    Down,
}

public sealed record MediaRef(string Id, string Kind, string Url, string Mime, DateTimeOffset ExpiresAt);

public sealed record SiteDto(
    string Id, string Name, string Timezone, SiteMode Mode, AlertMode AlertMode, AlertMode R0Mode,
    bool MonitoringEnabled, DateTimeOffset? PauseUntil, DateTimeOffset? UnattendedUntil, int RetentionHours,
    DateTimeOffset? ShadowStartedAt, int ShadowTargetDays, bool NowArmed, DateTimeOffset? NextChangeAt);

public sealed record SitePatch(string? Name, AlertMode? AlertMode, AlertMode? R0Mode, int? RetentionHours, bool? MonitoringEnabled);

public sealed record MinutesBody(int Minutes);

public sealed record CameraDto(
    string Id, string DeviceId, int Channel, string Name, CameraRole Role, bool Enabled, bool AiEnabled,
    bool Armed, ArmedPolicy ArmedPolicy, string Status, MediaRef? Snapshot, bool Calibrated, string? StreamUrl = null, string RoleSource = "owner");

/// <param name="StreamUrl">URL RTSP luồng phụ cho AI (MVP-1), không kèm mật khẩu; chuỗi rỗng để xóa.</param>
public sealed record CameraPatch(string? Name, CameraRole? Role, bool? Enabled, bool? AiEnabled, ArmedPolicy? ArmedPolicy, string? StreamUrl = null);

public sealed record DeviceDto(
    string Id, string Kind, string Vendor, string Host, int? HttpPort, string Username,
    string? Model, string? Firmware, string? Serial, string Status, DateTimeOffset? LastSeenAt, IReadOnlyList<CameraDto> Cameras);

public sealed record DeviceCreate(string? Vendor, string Host, int? HttpPort, string Username, string Password, int? Channels);

public sealed record CameraRef(string Id, string Name);

public sealed record SourceRef(string Type, string? Id);

public sealed record PersonRef(string Id, string Name);

/// <summary>Ảnh của thẻ cảnh báo. Lượt rời: người và xe lúc đến (owner = phiếu), người đang dắt xe và toàn cảnh (owner = lượt rời).</summary>
public sealed record AlertImages(IReadOnlyList<MediaRef>? Snapshot)
{
    public MediaRef? ArrivalPerson { get; init; }

    public MediaRef? ArrivalVehicle { get; init; }

    public MediaRef? Taker { get; init; }
}

public sealed record AlertDto(
    string Id, AlertLevel Level, string Code, string Title, AlertStatus Status, bool Shadow,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? FirstOutwardAt,
    CameraRef? Camera, SourceRef Source, string? TicketId, AlertImages Images, MediaRef? Clip,
    IReadOnlyList<object> Reasons, double? Score, PersonRef? AcknowledgedBy, PersonRef? ResolvedBy,
    Resolution? Resolution, string? Note);

public sealed record ResolveBody(Resolution Resolution, string? Note);

public sealed record SeenBody(DateTimeOffset ShownAt);

public sealed record SystemStatusItem(string Component, ComponentStatus Status, string? Code, string? Message, DateTimeOffset Since);

public sealed record StaffModeDto(bool Active, string? StartedBy, DateTimeOffset? EndsAt);

public sealed record CounterSnapshot(
    SiteDto Site, IReadOnlyList<object> Tickets, IReadOnlyList<object> Slots, IReadOnlyList<AlertDto> Alerts,
    IReadOnlyList<SystemStatusItem> System, StaffModeDto StaffMode, DateTimeOffset ServerTime, long StreamSeq);

public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);

public sealed record ErrorDetail(string Code, string Message, IReadOnlyDictionary<string, object?>? Details = null);

public sealed record ErrorBody(ErrorDetail Error);

public sealed record ClientDeviceDto(
    string Id, string? StaffId, string Name, ClientKind Kind, Role Role,
    DateTimeOffset CreatedAt, DateTimeOffset? LastSeenAt, DateTimeOffset? RevokedAt);

public sealed record MeDto(Role Role, string Name, string ClientId, string? StaffId, IReadOnlyList<string> Permissions);

public sealed record PairingCodeRequest(Role Role, ClientKind Kind);

public sealed record PairingCodeDto(string Code, string QrUrl, DateTimeOffset ExpiresAt);

public sealed record PairRequest(string Code, string DeviceName, ClientKind Kind);

public sealed record PairResult(string Token, ClientDeviceDto Client);

public sealed record BootstrapRequest(string? OwnerName, string? SiteName, string? DeviceName);

public sealed record WeeklyRuleDto(int Weekday, string OpenTime, string CloseTime);

public sealed record ScheduleExceptionDto(string Date, string Kind, string? OpenTime, string? CloseTime, string? Note);

public sealed record ScheduleDto(IReadOnlyList<WeeklyRuleDto> Weekly, IReadOnlyList<ScheduleExceptionDto> Exceptions);

public sealed record TelegramSettings(string Level, IReadOnlyList<string> ChatIds);

public sealed record AlertSettings(TelegramSettings Telegram, bool NoticeAfterHours, int TrayVolumeMin);

public sealed record AlertSettingsPatch(TelegramSettings? Telegram, bool? NoticeAfterHours, int? TrayVolumeMin);

public sealed record PrivacySettings(int RetentionHours, bool BlurFacesInCrops);

public sealed record PrivacyPatch(int? RetentionHours, bool? BlurFacesInCrops);

/// <param name="OnShift">Đang trong ca: apg-vision coi người dắt xe giống ảnh ngoại hình của người này là nhân viên (TUY-123).</param>
public sealed record StaffDto(string Id, string DisplayName, string Role, bool Active, DateTimeOffset CreatedAt, bool OnShift = false, int AppearancePhotos = 0);

public sealed record StaffCreate(string DisplayName, string Role);

public sealed record StaffPatch(string? DisplayName, bool? Active, bool? OnShift = null);

/// <summary>Ảnh ngoại hình nhân viên cho ca hiện tại (JPEG base64, toàn thân, mặc đồng phục nếu có). Xóa khi hết ca, tối đa 16 giờ.</summary>
public sealed record StaffAppearanceIn(string ImageBase64);

public sealed record HealthDto(
    ComponentStatus Status, IReadOnlyList<SystemStatusItem> Components, double Cpu, double Ram,
    double DiskFreeGb, long UptimeS, string Version);

public sealed record DailyMetrics(
    string Date, int Departures, int Alerts, int Notices, int FalseAlerts, double? LatencyP95Ms, int CoverageMinutesLost);

public sealed record IncidentDto(
    string Id, string Rule, string CameraId, string Severity, DateTimeOffset OpenedAt, DateTimeOffset LastEventAt,
    DateTimeOffset? ClosedAt, int EventCount, bool Shadow, string? RuleId, string Target);

public sealed record ZoneDto(
    string Id, string CameraId, string Kind, string? Label, double[][] PointsImg, double[][]? PointsGround,
    string? OutDirection, string? NvrRuleId, int? DepthOrder, string? NvrOutDirection = null);

/// <summary>Một vùng trong PUT /cameras/{id}/zones. <c>id</c> có thì giữ nguyên, không có thì tạo mới.</summary>
/// <param name="NvrOutDirection">Với door_line ánh xạ tới vạch trên đầu ghi: chiều sự kiện tính là "ra" (a_to_b | b_to_a | both).</param>
public sealed record ZoneIn(string? Id, string Kind, string? Label, double[][] PointsImg, string? OutDirection, string? NvrRuleId, int? DepthOrder, string? NvrOutDirection = null);

public sealed record ZonesPut(IReadOnlyList<ZoneIn> Zones);

public sealed record DiscoveryRequest(IReadOnlyList<string>? Subnets, IReadOnlyList<int>? Ports);

public sealed record DiscoveredDto(string Host, string? VendorGuess, string? Model, bool Onvif, IReadOnlyList<int> OpenPorts);

public sealed record DiscoveryJobDto(string JobId, string Status, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    IReadOnlyList<string> Scanned, IReadOnlyList<DiscoveredDto> Found);

public sealed record EventTestRequest(int? Seconds);

public sealed record EventTestItem(DateTimeOffset Ts, int Channel, string? CameraId, string? CameraName, string Kind, string State, string Target, string? RuleId, string? Direction);

/// <summary>Kết quả nghe thử: <c>smart</c> = có sự kiện phân tích (vùng/vạch, lọc người/xe), <c>motion_only</c> = chỉ motion thô.</summary>
public sealed record EventTestResult(int Seconds, int Heartbeats, string Verdict, IReadOnlyList<EventTestItem> Events);

public sealed record ZoneSyncResult(IReadOnlyList<ZoneIn> Zones, string Source);

public sealed record AuditEntryDto(string Id, DateTimeOffset Ts, string Actor, string Action, string? Target, string? Details);

public sealed record EraseRequest(DateTimeOffset From, DateTimeOffset To, string? CameraId);

public sealed record EraseResult(int DeletedMedia, long DeletedBytes);

public sealed record WalkRequest(string Action, string? Kind, string? CameraId, string? ExitZoneId, string? Lighting, string? WalkId);

public sealed record WalkDto(
    string Id, string Kind, string CameraId, string? CameraName, string? ExitZoneId, string Lighting,
    DateTimeOffset StartedAt, DateTimeOffset? StoppedAt, bool? Passed, bool? NvrEventSeen, bool? SmartEvent, long? LatencyMs,
    IReadOnlyList<EventTestItem> Events);

public sealed record CommissioningRunDto(
    string Id, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? Mode, string? Notes,
    IReadOnlyList<WalkDto> Walks, string SuggestedMode, string SuggestionReason);

public sealed record CommissioningFinish(string Mode, string? Notes);

public sealed record DistanceIn(int From, int To, double Meters);

/// <summary>POST /cameras/{id}/calibration: 4 điểm theo thứ tự gần-trái, gần-phải, xa-phải, xa-trái; khoảng cách 1→2 và 2→3.</summary>
public sealed record CalibrationIn(double[][] PointsImg, IReadOnlyList<DistanceIn> DistancesM);

public sealed record CalibrationDto(
    string CameraId, double[][] PointsImg, IReadOnlyList<DistanceIn> DistancesM, double[] Homography,
    double ReprojErrorM, string Quality, IReadOnlyList<string> Warnings, IReadOnlyList<double[][]> GridImg, DateTimeOffset CreatedAt);

public sealed record TicketDto(
    string Id, int DisplayNo, string CameraId, string? SlotId, string? SlotLabel, string State, string OwnerStatus,
    DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, string? CloseReason, MediaRef? VehicleImage, MediaRef? OwnerImage, int DwellMinutes);

public sealed record SlotViewDto(
    string Id, string Label, string CameraId, string State, string? TicketId, int? DepthOrder, double[][] PointsImg, DateTimeOffset Since);

public sealed record DepartureDto(
    string Id, string TicketId, DateTimeOffset TFirstOut, DateTimeOffset TCrossed, double Score, string Decision, bool Shadow,
    IReadOnlyList<Apg.Core.Parking.ScoreItem> ScoreBreakdown, long? LatencyMs, MediaRef? Clip = null);

public sealed record TicketDetailDto(TicketDto Ticket, DepartureDto? Departure);

// Shadow mode (TUY-126, docs/tech/08 mục 8.4).

/// <summary>Một mẫu trong hàng đợi gán nhãn. <c>departure_id</c> null là mẫu vé lost (hệ thống không thấy lượt rời).</summary>
public sealed record ReviewSampleDto(
    string Id,
    string Reason,
    string? Day,
    double Weight,
    string? DepartureId,
    string? TicketId,
    string? CameraId,
    long? TicketNo,
    DateTimeOffset? DepartedAt,
    DateTimeOffset? TicketOpenedAt,
    DateTimeOffset? TicketClosedAt,
    string? Decision,
    double? Score,
    string? Lighting,
    string? ClipMediaId,
    System.Text.Json.JsonElement? Reasons,
    string? Label,
    string? Reviewer,
    DateTimeOffset? ReviewedAt,
    string? Notes,
    MediaRef? Clip = null);

public sealed record ReviewLabelRequest(string Label, string? Notes);

public sealed record SampleDayRequest(string? Day);

public sealed record SampleDayResult(string Day, int Departures, int Alerted, int Staged, int SilentTotal, int RandomUnalerted, int LostTicket)
{
    /// <summary>Lượt rời silent không được lấy mẫu (để xóa clip sớm); không trả qua API.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string> UnsampledSilent { get; init; } = [];

    /// <summary>Số clip đã xóa sớm vì lượt rời silent không được lấy mẫu.</summary>
    public int ClipsDiscarded { get; init; }
}

public sealed record StagedWindowRequest(DateTimeOffset From, DateTimeOffset To, string? CameraId, string? Note);

public sealed record StagedWindowDto(string Id, string? CameraId, DateTimeOffset From, DateTimeOffset To, string? Note, string CreatedBy, DateTimeOffset CreatedAt);

/// <summary>
/// GET /setup/status (OB-4, OB-5): máy đã có chủ quán chưa; yêu cầu có đến từ chính máy quầy (127.0.0.1) không; với yêu cầu từ
/// máy quầy thì kèm loại mạng Windows và <c>PhonesBlocked</c> (mạng đang ở Công cộng nên điện thoại không vào được).
/// </summary>
public sealed record SetupStatusDto(bool HasOwner, bool Local, IReadOnlyList<Apg.Edge.Health.NetProfile>? Network = null, bool PhonesBlocked = false);
