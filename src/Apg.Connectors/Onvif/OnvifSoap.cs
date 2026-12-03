using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Apg.Connectors.Onvif;

/// <summary>
/// Client SOAP ONVIF tối giản (docs/tech/02 mục 2.4): WS-UsernameToken (PasswordDigest), không dùng WCF.
/// GetDeviceInformation, GetProfiles, GetStreamUri, GetSnapshotUri và sự kiện PullPoint (TUY-109).
/// </summary>
public sealed class OnvifSoap
{
    private static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Tds = "http://www.onvif.org/ver10/device/wsdl";
    private static readonly XNamespace Trt = "http://www.onvif.org/ver10/media/wsdl";
    private static readonly XNamespace Tt = "http://www.onvif.org/ver10/schema";
    private static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string DigestType = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest";

    private static readonly XmlReaderSettings XmlSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    private readonly HttpClient _http;
    private readonly string? _user;
    private readonly string? _password;
    private readonly TimeProvider _time;

    /// <param name="http">BaseAddress là địa chỉ thiết bị, ví dụ http://192.168.1.64.</param>
    public OnvifSoap(HttpClient http, string? user, string? password, TimeProvider? time = null)
    {
        _http = http;
        _user = user;
        _password = password;
        _time = time ?? TimeProvider.System;
    }

    public string DeviceServicePath { get; init; } = "/onvif/device_service";

    public string MediaServicePath { get; init; } = "/onvif/media_service";

    public string EventsServicePath { get; init; } = "/onvif/events_service";

    private const string ActCreatePullPoint = "http://www.onvif.org/ver10/events/wsdl/EventPortType/CreatePullPointSubscriptionRequest";
    private const string ActPull = "http://www.onvif.org/ver10/events/wsdl/PullPointSubscription/PullMessagesRequest";
    private const string ActRenew = "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager/RenewRequest";
    private const string ActUnsubscribe = "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager/UnsubscribeRequest";

    /// <summary>
    /// VideoSource → số kênh (1, 2, ... theo thứ tự xuất hiện trong GetProfiles). Khóa gồm cả token của VideoSourceConfiguration
    /// và SourceToken, vì thiết bị dùng một trong hai trong Source của tin sự kiện.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> GetVideoSourceChannelsAsync(CancellationToken ct)
    {
        var resp = await CallAsync(MediaServicePath, new XElement(Trt + "GetProfiles"), ct).ConfigureAwait(false);
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        var sources = new List<string>();
        foreach (var vsc in resp.Descendants(Tt + "VideoSourceConfiguration"))
        {
            var src = vsc.Element(Tt + "SourceToken")?.Value ?? (string?)vsc.Attribute("token") ?? "";
            if (!sources.Contains(src, StringComparer.Ordinal))
            {
                sources.Add(src);
            }

            var ch = sources.IndexOf(src) + 1;
            map.TryAdd(src, ch);
            if ((string?)vsc.Attribute("token") is { } t)
            {
                map.TryAdd(t, ch);
            }
        }

        return map;
    }

    public async Task<Uri> GetSnapshotUriAsync(string profileToken, CancellationToken ct)
    {
        var resp = await CallAsync(MediaServicePath, new XElement(Trt + "GetSnapshotUri", new XElement(Trt + "ProfileToken", profileToken)), ct).ConfigureAwait(false);
        return new Uri(resp.Descendants(Tt + "Uri").Single().Value.Trim());
    }

    /// <summary>Tạo PullPoint; thiết bị tự hủy sau <paramref name="termination"/> nếu không Renew.</summary>
    public async Task<PullPointSubscription> CreatePullPointAsync(TimeSpan termination, CancellationToken ct)
    {
        var body = new XElement(OnvifEventsXml.Tev + "CreatePullPointSubscription",
            new XElement(OnvifEventsXml.Tev + "InitialTerminationTime", Xml(termination)));
        var target = new Uri(EventsServicePath, UriKind.Relative);
        var resp = await CallAsync(target, body, ActCreatePullPoint, ct).ConfigureAwait(false);
        return OnvifEventsXml.ParseCreate(resp, _http.BaseAddress ?? new Uri("http://localhost/"));
    }

    /// <summary>Long-poll: thiết bị giữ yêu cầu tới <paramref name="timeout"/> nếu chưa có tin (thường 10 s).</summary>
    public async Task<IReadOnlyList<OnvifNotification>> PullMessagesAsync(PullPointSubscription sub, TimeSpan timeout, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sub);
        var body = new XElement(OnvifEventsXml.Tev + "PullMessages",
            new XElement(OnvifEventsXml.Tev + "Timeout", Xml(timeout)),
            new XElement(OnvifEventsXml.Tev + "MessageLimit", limit));
        return OnvifEventsXml.ParsePull(await CallAsync(sub.Address, body, ActPull, ct).ConfigureAwait(false));
    }

    public Task RenewAsync(PullPointSubscription sub, TimeSpan termination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sub);
        return CallAsync(sub.Address, new XElement(OnvifEventsXml.Wsnt + "Renew", new XElement(OnvifEventsXml.Wsnt + "TerminationTime", Xml(termination))), ActRenew, ct);
    }

    public Task UnsubscribeAsync(PullPointSubscription sub, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sub);
        return CallAsync(sub.Address, new XElement(OnvifEventsXml.Wsnt + "Unsubscribe"), ActUnsubscribe, ct);
    }

    private static string Xml(TimeSpan t) => System.Xml.XmlConvert.ToString(t);

    public async Task<IReadOnlyDictionary<string, string>> GetDeviceInformationAsync(CancellationToken ct)
    {
        var resp = await CallAsync(DeviceServicePath, new XElement(Tds + "GetDeviceInformation"), ct).ConfigureAwait(false);
        var info = resp.Descendants(Tds + "GetDeviceInformationResponse").Single();
        return info.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<(string Token, string Name, int Width, int Height)>> GetProfilesAsync(CancellationToken ct)
    {
        var resp = await CallAsync(MediaServicePath, new XElement(Trt + "GetProfiles"), ct).ConfigureAwait(false);
        return resp.Descendants(Trt + "Profiles").Select(p =>
        {
            var res = p.Descendants(Tt + "Resolution").FirstOrDefault();
            return ((string?)p.Attribute("token") ?? "",
                (string?)p.Element(Tt + "Name") ?? "",
                (int?)res?.Element(Tt + "Width") ?? 0,
                (int?)res?.Element(Tt + "Height") ?? 0);
        }).ToList();
    }

    public async Task<Uri> GetStreamUriAsync(string profileToken, CancellationToken ct)
    {
        var body = new XElement(Trt + "GetStreamUri",
            new XElement(Trt + "StreamSetup",
                new XElement(Tt + "Stream", "RTP-Unicast"),
                new XElement(Tt + "Transport", new XElement(Tt + "Protocol", "RTSP"))),
            new XElement(Trt + "ProfileToken", profileToken));
        var resp = await CallAsync(MediaServicePath, body, ct).ConfigureAwait(false);
        return new Uri(resp.Descendants(Tt + "Uri").Single().Value.Trim());
    }

    /// <summary>Gói body vào envelope SOAP 1.2 kèm WS-Security, gửi, và ném <see cref="OnvifFaultException"/> nếu có Fault.</summary>
    public Task<XDocument> CallAsync(string path, XElement body, CancellationToken ct) =>
        CallAsync(new Uri(path, UriKind.Relative), body, null, ct);

    /// <summary>Như trên, gửi tới địa chỉ bất kỳ (subscription của PullPoint) kèm WS-Addressing Action/To nếu có.</summary>
    public async Task<XDocument> CallAsync(Uri target, XElement body, string? action, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(target);
        var to = target.IsAbsoluteUri ? target : new Uri(_http.BaseAddress ?? new Uri("http://localhost/"), target);
        var envelope = new XDocument(new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", Soap),
            new XElement(Soap + "Header",
                SecurityHeader(),
                action is null ? null : new XElement(OnvifEventsXml.Wsa + "Action", new XAttribute(Soap + "mustUnderstand", "1"), action),
                action is null ? null : new XElement(OnvifEventsXml.Wsa + "To", new XAttribute(Soap + "mustUnderstand", "1"), to.ToString())),
            new XElement(Soap + "Body", body)));

        using var content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/soap+xml");
        using var resp = await _http.PostAsync(target, content, ct).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            throw new OnvifFaultException("HTTP 401", 401);
        }

        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        XDocument doc;
        try
        {
            using var sr = new StringReader(text);
            using var xr = XmlReader.Create(sr, XmlSettings);
            doc = XDocument.Load(xr);
        }
        catch (XmlException) when (!resp.IsSuccessStatusCode)
        {
            throw new OnvifFaultException($"HTTP {(int)resp.StatusCode}", (int)resp.StatusCode);
        }

        var fault = doc.Descendants(Soap + "Fault").FirstOrDefault();
        if (fault is not null)
        {
            var reason = fault.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, "Text", StringComparison.Ordinal))?.Value ?? "SOAP Fault";
            var codes = string.Join(" ", fault.Descendants().Where(e => string.Equals(e.Name.LocalName, "Value", StringComparison.Ordinal)).Select(e => e.Value));
            throw new OnvifFaultException($"{reason} [{codes}]", (int)resp.StatusCode);
        }

        return doc;
    }

    private XElement? SecurityHeader()
    {
        if (_user is null)
        {
            return null;
        }

        var nonce = RandomNumberGenerator.GetBytes(16);
        var created = _time.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        return new XElement(Wsse + "Security",
            new XAttribute(Soap + "mustUnderstand", "1"),
            new XElement(Wsse + "UsernameToken",
                new XElement(Wsse + "Username", _user),
                new XElement(Wsse + "Password", new XAttribute("Type", DigestType), PasswordDigest(nonce, created, _password ?? "")),
                new XElement(Wsse + "Nonce", Convert.ToBase64String(nonce)),
                new XElement(Wsu + "Created", created)));
    }

    /// <summary>Base64(SHA1(nonce + created + password)) theo WS-UsernameToken Profile 1.0.</summary>
    internal static string PasswordDigest(byte[] nonce, string created, string password)
    {
        var c = Encoding.UTF8.GetBytes(created);
        var p = Encoding.UTF8.GetBytes(password);
        var all = new byte[nonce.Length + c.Length + p.Length];
        nonce.CopyTo(all, 0);
        c.CopyTo(all, nonce.Length);
        p.CopyTo(all, nonce.Length + c.Length);
#pragma warning disable CA5350 // SHA1 là bắt buộc theo chuẩn WS-UsernameToken, không phải lựa chọn của ta.
        return Convert.ToBase64String(SHA1.HashData(all));
#pragma warning restore CA5350
    }
}

public sealed class OnvifFaultException : Exception
{
    public OnvifFaultException(string message, int httpStatus)
        : base(message)
    {
        HttpStatus = httpStatus;
    }

    public OnvifFaultException()
    {
    }

    public OnvifFaultException(string message)
        : base(message)
    {
    }

    public OnvifFaultException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public int HttpStatus { get; }

    /// <summary>Sai tài khoản: HTTP 401 hoặc SOAP Fault <c>ter:NotAuthorized</c>.</summary>
    public bool NotAuthorized => HttpStatus == 401 || Message.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase);
}
