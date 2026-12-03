using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Apg.Core.Events;

namespace Apg.Connectors.Onvif;

/// <summary>Một NotificationMessage của ONVIF (tt:Message): topic, thời điểm, các SimpleItem của Source và Data.</summary>
public sealed record OnvifNotification(
    string Topic,
    DateTimeOffset? UtcTime,
    string? PropertyOperation,
    IReadOnlyDictionary<string, string> Source,
    IReadOnlyDictionary<string, string> Data);

/// <summary>Kết quả CreatePullPointSubscription: địa chỉ subscription (tuyệt đối) và lúc hết hạn theo thiết bị.</summary>
public sealed record PullPointSubscription(Uri Address, DateTimeOffset? TerminationTime);

/// <summary>Phần sự kiện của ONVIF Profile S/T (docs/tech/02 mục 2.4): PullPoint, PullMessages, Renew, Unsubscribe.</summary>
public static class OnvifEventsXml
{
    public static readonly XNamespace Tev = "http://www.onvif.org/ver10/events/wsdl";
    public static readonly XNamespace Wsnt = "http://docs.oasis-open.org/wsn/b-2";
    public static readonly XNamespace Wsa = "http://www.w3.org/2005/08/addressing";
    public static readonly XNamespace Tt = "http://www.onvif.org/ver10/schema";

    public static PullPointSubscription ParseCreate(XDocument resp, Uri deviceBase)
    {
        ArgumentNullException.ThrowIfNull(resp);
        var addr = resp.Descendants(Wsa + "Address").FirstOrDefault()?.Value.Trim()
            ?? throw new OnvifFaultException("CreatePullPointSubscription không trả SubscriptionReference/Address");
        var term = resp.Descendants(Wsnt + "TerminationTime").FirstOrDefault()?.Value;
        return new PullPointSubscription(Absolute(addr, deviceBase), ParseTime(term));
    }

    /// <summary>
    /// Đọc PullMessagesResponse. Topic giữ nguyên dạng chuỗi (bỏ tiền tố namespace như "tns1:"), SimpleItem của Source và Data
    /// thành từ điển. Bỏ qua tin không có tt:Message.
    /// </summary>
    public static IReadOnlyList<OnvifNotification> ParsePull(XDocument resp)
    {
        ArgumentNullException.ThrowIfNull(resp);
        var list = new List<OnvifNotification>();
        foreach (var n in resp.Descendants(Wsnt + "NotificationMessage"))
        {
            var topic = n.Element(Wsnt + "Topic")?.Value.Trim() ?? "";
            var msg = n.Descendants(Tt + "Message").FirstOrDefault();
            if (msg is null)
            {
                continue;
            }

            static Dictionary<string, string> Items(XElement? e) =>
                e?.Elements(Tt + "SimpleItem").Where(i => i.Attribute("Name") is not null)
                    .GroupBy(i => (string)i.Attribute("Name")!, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => (string?)g.First().Attribute("Value") ?? "", StringComparer.Ordinal)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);

            list.Add(new OnvifNotification(
                StripPrefixes(topic),
                ParseTime((string?)msg.Attribute("UtcTime")),
                (string?)msg.Attribute("PropertyOperation"),
                Items(msg.Element(Tt + "Source")),
                Items(msg.Element(Tt + "Data"))));
        }

        return list;
    }

    /// <summary>"tns1:RuleEngine/CellMotionDetector/Motion" → "RuleEngine/CellMotionDetector/Motion".</summary>
    public static string StripPrefixes(string topic) =>
        string.Join('/', topic.Split('/').Select(p => p.Contains(':', StringComparison.Ordinal) ? p[(p.IndexOf(':', StringComparison.Ordinal) + 1)..] : p));

    // Trên Linux "/onvif/x" cũng parse được thành file:///onvif/x, nên chỉ nhận URI tuyệt đối http(s).
    private static Uri Absolute(string addr, Uri deviceBase) =>
        Uri.TryCreate(addr, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u : new Uri(deviceBase, addr);

    private static DateTimeOffset? ParseTime(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
}

/// <summary>
/// Đổi tin ONVIF thành <see cref="NvrEvent"/> (docs/tech/02 mục 2.4). Topic thường gặp:
/// <c>RuleEngine/CellMotionDetector/Motion</c> (IsMotion), <c>VideoSource/MotionAlarm</c> (State),
/// <c>RuleEngine/LineDetector/Crossed</c>, <c>RuleEngine/FieldDetector/ObjectsInside</c> (IsInside),
/// <c>VideoSource/GlobalSceneChange/ImagingService</c> (State, che/xoay camera). Kênh lấy theo thứ tự VideoSource
/// (Source: VideoSourceConfigurationToken hoặc VideoSourceToken hoặc Source).
/// </summary>
public static class OnvifEventMapper
{
    public static NvrEvent? Map(string deviceId, OnvifNotification n, IReadOnlyDictionary<string, int> sourceToChannel, DateTimeOffset received)
    {
        ArgumentNullException.ThrowIfNull(n);
        ArgumentNullException.ThrowIfNull(sourceToChannel);
        var topic = n.Topic;
        NvrEventKind kind;
        bool? on;
        if (topic.EndsWith("CellMotionDetector/Motion", StringComparison.OrdinalIgnoreCase))
        {
            (kind, on) = (NvrEventKind.Motion, Bool(n.Data, "IsMotion"));
        }
        else if (topic.EndsWith("VideoSource/MotionAlarm", StringComparison.OrdinalIgnoreCase))
        {
            (kind, on) = (NvrEventKind.Motion, Bool(n.Data, "State"));
        }
        else if (topic.Contains("LineDetector/Crossed", StringComparison.OrdinalIgnoreCase))
        {
            (kind, on) = (NvrEventKind.LineCross, null); // xung, không có trạng thái
        }
        else if (topic.Contains("FieldDetector/ObjectsInside", StringComparison.OrdinalIgnoreCase))
        {
            (kind, on) = (NvrEventKind.Intrusion, Bool(n.Data, "IsInside"));
        }
        else if (topic.Contains("GlobalSceneChange", StringComparison.OrdinalIgnoreCase) || topic.Contains("Tamper", StringComparison.OrdinalIgnoreCase))
        {
            (kind, on) = (NvrEventKind.Tamper, Bool(n.Data, "State"));
        }
        else
        {
            return null;
        }

        // "Initialized" là ảnh chụp trạng thái lúc vừa đăng ký: chỉ phát nếu đang bật.
        if (string.Equals(n.PropertyOperation, "Initialized", StringComparison.OrdinalIgnoreCase) && on is not true)
        {
            return null;
        }

        var token = n.Source.GetValueOrDefault("VideoSourceConfigurationToken")
            ?? n.Source.GetValueOrDefault("VideoSourceToken")
            ?? n.Source.GetValueOrDefault("Source");
        var channel = token is not null && sourceToChannel.TryGetValue(token, out var ch) ? ch : 1;
        var state = on switch { true => EventState.Start, false => EventState.Stop, null => EventState.Pulse };
        var raw = JsonSerializer.SerializeToElement(new { topic, n.PropertyOperation, source = n.Source, data = n.Data });
        return new NvrEvent(deviceId, channel, kind, state, EventTarget.Unknown, n.Source.GetValueOrDefault("Rule"),
            null, n.UtcTime, received, raw);
    }

    private static bool? Bool(IReadOnlyDictionary<string, string> d, string key) =>
        d.TryGetValue(key, out var v) ? v.Equals("true", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "1", StringComparison.Ordinal) : null;
}
