using System.Text.Json;
using System.Text.Json.Serialization;

namespace Apg.Core.Parking;

/// <summary>
/// Giao thức giữa apg-edge và tiến trình con <c>apg-vision serve</c> (docs/tech/01 mục 1.3): mỗi dòng một JSON.
/// apg-vision ghi <see cref="VisionOut"/> ra stdout (log ra stderr), đọc <see cref="VisionIn"/> từ stdin.
/// Không có khung hình qua ranh giới này, chỉ metadata. Bản MVP-1 dùng stdio thay named pipe + MessagePack: đơn giản,
/// chạy được mọi nền, đủ cho vài chục tin mỗi giây.
/// </summary>
public static class VisionIpc
{
    public const int Version = 1;

    public static readonly JsonSerializerOptions Json = Create();

    public static string Write<T>(T msg) => JsonSerializer.Serialize(msg, Json);

    public static T? Read<T>(string line) => JsonSerializer.Deserialize<T>(line, Json);

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        return o;
    }
}

/// <summary>
/// Tin từ apg-vision. <c>Type</c>: hello | slot | ticket (kèm <c>Change</c>: opened | updated | closed) | door_exit | departure
/// (departure kèm <c>Lighting</c>: day | ir, đo từ độ bão hòa màu của khung)
/// | image (JPEG <c>ImageKind</c>: arrival_vehicle / arrival_person của vé <c>OwnerId</c>, taker / snapshot của lượt rời <c>OwnerId</c>, ở <c>ImagePath</c>)
/// | clip (MP4 10 s trước + 10 s sau lượt rời <c>DepartureId</c>, ở <c>ClipPath</c>; apg-edge mã hóa, lưu rồi xóa file) | stats | error | eof.
/// </summary>
public sealed record VisionOut(
    string Type,
    DateTimeOffset At,
    string CameraId,
    SlotChange? Slot = null,
    string? Change = null,
    Ticket? Ticket = null,
    DoorExit? DoorExit = null,
    string? DepartureId = null,
    Departure? Departure = null,
    DepartureFeatures? Features = null,
    DepartureScore? Score = null,
    VisionStats? Stats = null,
    string? Message = null,
    int? Version = null,
    string? ClipPath = null,
    string? Lighting = null,
    string? ImageKind = null,
    string? OwnerId = null,
    string? ImagePath = null)
{
    public static IEnumerable<VisionOut> From(string cameraId, PipelineOutput o)
    {
        ArgumentNullException.ThrowIfNull(o);
        switch (o)
        {
            case SlotChanged s:
                yield return new VisionOut("slot", s.At, cameraId, Slot: s.Change);
                break;
            case TicketChanged t:
                yield return new VisionOut("ticket", t.At, cameraId, Ticket: t.Change.Ticket, Change: t.Change switch
                {
                    TicketOpened => "opened",
                    TicketClosed => "closed",
                    _ => "updated",
                });
                break;
            case DoorExited d:
                yield return new VisionOut("door_exit", d.At, cameraId, DoorExit: d.Exit);
                break;
            case DepartureScored ds:
                yield return new VisionOut("departure", ds.At, cameraId, Ticket: ds.Ticket, DepartureId: ds.DepartureId,
                    Departure: ds.Departure, Features: ds.Features, Score: ds.Score);
                break;
        }
    }
}

/// <summary>Số liệu định kỳ (10 s) của một camera: khung đã xử lý, fps thật, độ trễ detector.</summary>
/// <param name="Active">Đang ở chế độ hoạt động (chạy detector) hay nhàn.</param>
/// <param name="ActiveFraction">Tỉ lệ khung chạy detector trong 10 s vừa qua.</param>
public sealed record VisionStats(long Frames, double FpsIn, double FrameP50Ms, double FrameP95Ms, string Detector, string? Reid,
    bool? Active = null, double? ActiveFraction = null, string? HwAccel = null);

/// <summary>
/// Tin từ apg-edge. <c>Type</c>: state (giám sát, chế độ xếp xe, camera cửa còn sống, số phiếu tiếp theo) | door_exit (lần ra cửa
/// từ sự kiện đầu ghi) | staff (bộ ảnh nhân viên đang trong ca, TUY-123) | wake (sự kiện đầu ghi trên camera này: chuyển sang chế độ hoạt động <c>Seconds</c> giây) | stop.
/// </summary>
public sealed record VisionIn(
    string Type,
    bool? Armed = null,
    bool? StaffMode = null,
    bool? DoorCameraHealthy = null,
    int? NextTicketNo = null,
    string? DoorCameraId = null,
    DateTimeOffset? Ts = null,
    string? Source = null,
    double? Seconds = null,
    IReadOnlyList<StaffRef>? Staff = null);

/// <summary>Ảnh ngoại hình của một nhân viên đang trong ca (file JPEG tạm; apg-vision tính embedding rồi xóa file).</summary>
public sealed record StaffRef(string Id, IReadOnlyList<string> Images);
