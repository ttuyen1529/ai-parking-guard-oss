using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Apg.Core.Events;

namespace Apg.Connectors.Hikvision;

/// <summary>
/// Chuyển một phần của <c>/ISAPI/Event/notification/alertStream</c> (XML <c>EventNotificationAlert</c>,
/// đời mới có JSON) thành <see cref="NvrEvent"/> thô. Bản tin "active" ra <see cref="EventState.Pulse"/>,
/// "inactive" ra <see cref="EventState.Stop"/>; <see cref="EventStateCoalescer"/> gộp thành Start/Stop.
/// <para>Tên trường dựa trên tài liệu ISAPI công khai; phải kiểm lại trên fixture thật theo model/firmware (TUY-100).</para>
/// </summary>
public static class HikvisionEventParser
{
    private static readonly XmlReaderSettings XmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
    };

    /// <returns>Sự kiện đã chuẩn hóa, hoặc null nếu phần này không phải sự kiện ta dùng (ảnh JPEG, eventType lạ).</returns>
    public static NvrEvent? Parse(string deviceId, ReadOnlySpan<byte> body, string? contentType, DateTimeOffset received)
    {
        if (contentType is not null && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(body).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        Fields f;
        if (text[0] == '{')
        {
            f = FromJson(text);
        }
        else if (text[0] == '<')
        {
            f = FromXml(text);
        }
        else
        {
            return null;
        }

        var kind = MapKind(f.EventType, f.EventState);
        if (kind is null)
        {
            return null;
        }

        var state = kind == NvrEventKind.Heartbeat
            ? EventState.Pulse
            : string.Equals(f.EventState, "inactive", StringComparison.OrdinalIgnoreCase) ? EventState.Stop : EventState.Pulse;

        return new NvrEvent(
            deviceId,
            kind == NvrEventKind.Heartbeat ? 0 : f.Channel,
            kind.Value,
            state,
            MapTarget(f.TargetType),
            f.RegionId,
            kind == NvrEventKind.LineCross ? MapDirection(f.Direction) : null,
            f.DateTime,
            received,
            JsonSerializer.SerializeToElement(new RawBody(text[0] == '{' ? "json" : "xml", text), RawBodyContext.Default.RawBody));
    }

    internal static NvrEventKind? MapKind(string? eventType, string? eventState) => eventType?.ToUpperInvariant() switch
    {
        "VMD" => NvrEventKind.Motion,
        "LINEDETECTION" => NvrEventKind.LineCross,
        "FIELDDETECTION" => NvrEventKind.Intrusion,
        "REGIONENTRANCE" => NvrEventKind.RegionEnter,
        "REGIONEXITING" => NvrEventKind.RegionExit,
        // Nhiều firmware gửi videoloss "inactive" định kỳ làm heartbeat.
        "VIDEOLOSS" => string.Equals(eventState, "inactive", StringComparison.OrdinalIgnoreCase) ? NvrEventKind.Heartbeat : NvrEventKind.VideoLoss,
        "SHELTERALARM" => NvrEventKind.Tamper,
        "IO" => NvrEventKind.IoAlarm,
        _ => null,
    };

    internal static EventTarget MapTarget(string? t) => t?.ToUpperInvariant() switch
    {
        "HUMAN" => EventTarget.Human,
        "VEHICLE" => EventTarget.Vehicle,
        _ => EventTarget.Unknown,
    };

    internal static LineDirection MapDirection(string? d) => d?.ToUpperInvariant() switch
    {
        "LEFT-RIGHT" or "A-B" => LineDirection.AToB,
        "RIGHT-LEFT" or "B-A" => LineDirection.BToA,
        _ => LineDirection.Both,
    };

    private static Fields FromXml(string text)
    {
        XDocument doc;
        using (var sr = new StringReader(text))
        using (var xr = XmlReader.Create(sr, XmlSettings))
        {
            doc = XDocument.Load(xr);
        }

        var root = doc.Root!;
        string? First(string name) => root.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.Ordinal))?.Value.Trim();

        return new Fields(
            EventType: First("eventType"),
            EventState: First("eventState"),
            Channel: ParseInt(First("channelID")) ?? ParseInt(First("dynChannelID")) ?? 0,
            DateTime: ParseDate(First("dateTime")),
            RegionId: First("regionID"),
            TargetType: First("targetType"),
            Direction: First("direction") ?? First("directionSensitivity"));
    }

    private static Fields FromJson(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        string? Str(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
                ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()
                : null;

        // Đời mới đặt chi tiết trong một mảng, ví dụ "DetectionRegionList" hoặc theo tên sự kiện.
        string? Deep(string name)
        {
            var direct = Str(root, name);
            if (direct is not null)
            {
                return direct;
            }

            foreach (var prop in root.EnumerateObject())
            {
                var v = prop.Value;
                var first = v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? v[0] : v;
                var found = Str(first, name);
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }

        return new Fields(
            EventType: Str(root, "eventType"),
            EventState: Str(root, "eventState"),
            Channel: ParseInt(Str(root, "channelID")) ?? ParseInt(Str(root, "dynChannelID")) ?? 0,
            DateTime: ParseDate(Str(root, "dateTime")),
            RegionId: Deep("regionID"),
            TargetType: Deep("targetType"),
            Direction: Deep("direction") ?? Deep("directionSensitivity"));
    }

    private static int? ParseInt(string? s) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static DateTimeOffset? ParseDate(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var v) ? v : null;

    private sealed record Fields(
        string? EventType,
        string? EventState,
        int Channel,
        DateTimeOffset? DateTime,
        string? RegionId,
        string? TargetType,
        string? Direction);
}
