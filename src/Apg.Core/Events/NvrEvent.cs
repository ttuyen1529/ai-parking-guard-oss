using System.Text.Json;

namespace Apg.Core.Events;

/// <summary>Loại sự kiện đã chuẩn hóa từ mọi hãng (docs/tech/02 mục 2.1).</summary>
public enum NvrEventKind
{
    Motion,
    LineCross,
    Intrusion,
    RegionEnter,
    RegionExit,
    VideoLoss,
    Tamper,
    IoAlarm,
    Heartbeat,
}

/// <summary>Start/Stop là khoảng; Pulse là một lần (hoặc bản tin "còn active" chưa gộp).</summary>
public enum EventState
{
    Start,
    Stop,
    Pulse,
}

/// <summary>"Vehicle" của đầu ghi thường là ô tô, có thể bỏ sót xe máy.</summary>
public enum EventTarget
{
    Unknown,
    Human,
    Vehicle,
}

public enum LineDirection
{
    Both,
    AToB,
    BToA,
}

/// <summary>
/// Sự kiện đầu ghi đã chuẩn hóa. Mọi logic dùng <see cref="TsReceived"/> (giờ PC), không dùng giờ đầu ghi.
/// </summary>
/// <param name="DeviceId">Id thiết bị trong DB của edge.</param>
/// <param name="Channel">Kênh trên đầu ghi, 1-based. 0 = sự kiện cấp thiết bị (heartbeat, IO).</param>
/// <param name="RuleId">Số thứ tự vùng/vạch trên đầu ghi, nếu có.</param>
/// <param name="Raw">Bản gốc để debug, không lưu lâu.</param>
public sealed record NvrEvent(
    string DeviceId,
    int Channel,
    NvrEventKind Kind,
    EventState State,
    EventTarget Target,
    string? RuleId,
    LineDirection? Direction,
    DateTimeOffset? TsDevice,
    DateTimeOffset TsReceived,
    JsonElement Raw);
