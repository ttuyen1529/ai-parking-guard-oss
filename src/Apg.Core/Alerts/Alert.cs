namespace Apg.Core.Alerts;

public enum AlertLevel
{
    Notice,
    Alert,
    Critical,
    System,
}

public enum AlertStatus
{
    Active,
    Acknowledged,
    Unacknowledged,
    Resolved,
}

public enum AlertSourceType
{
    Incident,
    Departure,
    System,
}

/// <summary>Kết quả phản hồi, cũng là nhãn huấn luyện cho P3 (docs/tech/04 mục 4.6).</summary>
public enum Resolution
{
    Normal,
    Owner,
    Acquaintance,
    Staff,
    FalseDetection,
    SuspiciousChecked,
    Theft,
    Unknown,
}

public enum Sound
{
    /// <summary>"Ting" nhẹ cho thông báo mềm, không phải chuông.</summary>
    Notice,
    Alert,
    SystemError,
}

/// <summary>Bản ghi bảng <c>alert</c>. <see cref="Shadow"/> = true thì không gửi kênh nào (<c>delivered = false</c>).</summary>
public sealed record Alert(
    string Id,
    AlertSourceType SourceType,
    string? SourceId,
    AlertLevel Level,
    string Code,
    string Title,
    AlertStatus Status,
    bool Shadow,
    string? CameraId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AcknowledgedAt = null,
    DateTimeOffset? ResolvedAt = null,
    Resolution? Resolution = null,
    string? ResolvedBy = null,
    int Reminders = 0)
{
    public bool Delivered => !Shadow;
}

/// <summary>Yêu cầu tạo/nâng cấp cảnh báo từ một nguồn (R0, lượt rời, hệ thống).</summary>
public sealed record AlertRequest(
    AlertSourceType SourceType,
    string? SourceId,
    AlertLevel Level,
    string Code,
    string Title,
    string? CameraId,
    bool Shadow);

public abstract record AlertEffect;

public sealed record AlertCreated(Alert Alert) : AlertEffect;

public sealed record AlertUpdated(Alert Alert) : AlertEffect;

/// <summary>Tin <c>sound.play</c> tới tray và màn hình quầy.</summary>
public sealed record PlaySound(Sound Sound, string AlertId, bool Repeat) : AlertEffect;
