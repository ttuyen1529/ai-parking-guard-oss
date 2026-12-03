using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;
using Apg.Connectors.Streaming;

namespace Apg.Edge.Devices;

/// <param name="ChannelNames">OB-9: tên kênh đặt trên đầu ghi, phần tử i là kênh i+1; null khi hãng không trả.</param>
public sealed record ProbeResult(string Vendor, string? Model, string? Firmware, string? Serial, int Channels, IReadOnlyList<string>? ChannelNames = null);

public sealed class ProbeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Dò đầu ghi khi thêm thiết bị (POST /devices): hãng, model, firmware, số kênh (docs/tech/02).</summary>
public static class DeviceProbe
{
    private static readonly XmlReaderSettings XmlSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    public static async Task<ProbeResult> ProbeAsync(Uri baseUri, string? vendor, string user, string password, CancellationToken ct)
    {
        using var http = NvrHttpClient.Create(baseUri, user, password);
        http.Timeout = TimeSpan.FromSeconds(8);
        var tried = new List<string>();

        if (vendor is null or "hikvision")
        {
            var r = await TryHikvision(http, ct).ConfigureAwait(false);
            if (r is not null)
            {
                return r;
            }

            tried.Add("hikvision");
        }

        if (vendor is null or "dahua")
        {
            var r = await TryDahua(http, ct).ConfigureAwait(false);
            if (r is not null)
            {
                return r;
            }

            tried.Add("dahua");
        }

        // TUY-109: camera/đầu ghi hãng khác qua ONVIF (chỉ khi người cài chọn "onvif", hoặc hai hãng trên đều không trả lời).
        if (vendor is null or "onvif")
        {
            var r = await TryOnvif(http, user, password, ct).ConfigureAwait(false);
            if (r is not null)
            {
                return r;
            }

            tried.Add("onvif");
        }

        throw new ProbeException("vendor_unsupported", $"Không nhận ra đầu ghi (đã thử {string.Join(", ", tried)}).");
    }

    private static async Task<ProbeResult?> TryOnvif(HttpClient http, string user, string password, CancellationToken ct)
    {
        var soap = new Apg.Connectors.Onvif.OnvifSoap(http, user, password);
        try
        {
            var info = await soap.GetDeviceInformationAsync(ct).ConfigureAwait(false);
            var channels = (await soap.GetVideoSourceChannelsAsync(ct).ConfigureAwait(false)).Values.DefaultIfEmpty(1).Max();
            return new ProbeResult("onvif", $"{info.GetValueOrDefault("Manufacturer")} {info.GetValueOrDefault("Model")}".Trim(),
                info.GetValueOrDefault("FirmwareVersion"), info.GetValueOrDefault("SerialNumber"), channels);
        }
        catch (Apg.Connectors.Onvif.OnvifFaultException e) when (e.NotAuthorized)
        {
            throw new ProbeException("device_auth_failed", "Sai tài khoản ONVIF.");
        }
        catch (Exception e) when (e is Apg.Connectors.Onvif.OnvifFaultException or HttpRequestException or TaskCanceledException or InvalidOperationException or XmlException)
        {
            return null;
        }
    }

    private static async Task<ProbeResult?> TryHikvision(HttpClient http, CancellationToken ct)
    {
        var info = await Get(http, "/ISAPI/System/deviceInfo", ct).ConfigureAwait(false);
        if (info is null)
        {
            return null;
        }

        var doc = LoadXml(info);
        string? F(string n) => doc?.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, n, StringComparison.Ordinal))?.Value;

        var channels = 1;
        IReadOnlyList<string>? names = null;
        var chXml = await Get(http, "/ISAPI/ContentMgmt/InputProxy/channels", ct).ConfigureAwait(false);
        if (chXml is not null && LoadXml(chXml) is { } chDoc)
        {
            var list = chDoc.Descendants().Where(e => string.Equals(e.Name.LocalName, "InputProxyChannel", StringComparison.Ordinal)).ToList();
            channels = Math.Max(1, list.Count);
            names = HikvisionChannelNames(list);
        }

        return new ProbeResult("hikvision", F("model"), F("firmwareVersion"), F("serialNumber"), channels, names);
    }

    private static async Task<ProbeResult?> TryDahua(HttpClient http, CancellationToken ct)
    {
        var info = await Get(http, "/cgi-bin/magicBox.cgi?action=getSystemInfo", ct).ConfigureAwait(false);
        if (info is null || !info.Contains('=', StringComparison.Ordinal))
        {
            return null;
        }

        var kv = ParseKv(info);
        var ver = ParseKv(await Get(http, "/cgi-bin/magicBox.cgi?action=getSoftwareVersion", ct).ConfigureAwait(false) ?? "");
        var ch = ParseKv(await Get(http, "/cgi-bin/magicBox.cgi?action=getProductDefinition&name=MaxRemoteInputChannels", ct).ConfigureAwait(false) ?? "");
        var channels = ch.Values.Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).FirstOrDefault();
        channels = Math.Max(1, channels);
        var titles = await Get(http, "/cgi-bin/configManager.cgi?action=getConfig&name=ChannelTitle", ct).ConfigureAwait(false);
        return new ProbeResult("dahua", kv.GetValueOrDefault("deviceType"), ver.GetValueOrDefault("version"), kv.GetValueOrDefault("serialNumber"), channels,
            titles is null ? null : DahuaChannelTitles(titles, channels));
    }

    /// <summary>Hikvision <c>InputProxyChannel</c>: <c>&lt;id&gt;</c> là số kênh, <c>&lt;name&gt;</c> là tên chủ quán đặt.</summary>
    private static string[] HikvisionChannelNames(List<XElement> channels)
    {
        var names = new string[channels.Count];
        for (var i = 0; i < channels.Count; i++)
        {
            string? V(string n) => channels[i].Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, n, StringComparison.Ordinal))?.Value.Trim();
            var idx = int.TryParse(V("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id >= 1 && id <= channels.Count ? id - 1 : i;
            names[idx] = V("name") ?? "";
        }

        return names;
    }

    /// <summary>Dahua <c>table.ChannelTitle[0].Name=Bai xe</c> (chỉ số từ 0).</summary>
    public static string[] DahuaChannelTitles(string text, int channels)
    {
        ArgumentNullException.ThrowIfNull(text);
        var names = new string[channels];
        Array.Fill(names, "");
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            const string Prefix = "table.ChannelTitle[";
            var close = line.IndexOf("].Name=", StringComparison.Ordinal);
            if (line.StartsWith(Prefix, StringComparison.Ordinal) && close > Prefix.Length
                && int.TryParse(line.AsSpan(Prefix.Length, close - Prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < channels)
            {
                names[i] = line[(close + "].Name=".Length)..];
            }
        }

        return names;
    }

    private static async Task<string?> Get(HttpClient http, string path, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await http.GetAsync(new Uri(path, UriKind.Relative), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new ProbeException("device_unreachable", $"Không kết nối được tới thiết bị: {ex.Message}");
        }

        using (resp)
        {
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new ProbeException("device_auth_failed", "Sai tài khoản hoặc mật khẩu đầu ghi.");
            }

            return resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
        }
    }

    private static XDocument? LoadXml(string text)
    {
        try
        {
            using var sr = new StringReader(text);
            using var xr = XmlReader.Create(sr, XmlSettings);
            return XDocument.Load(xr);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> ParseKv(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                var key = line[..eq];
                d[key.Contains('.', StringComparison.Ordinal) ? key[(key.LastIndexOf('.') + 1)..] : key] = line[(eq + 1)..];
            }
        }

        return d;
    }
}

/// <summary>Lấy ảnh JPEG từ đầu ghi theo hãng (main stream cho ảnh sắc nét).</summary>
public static class Snapshots
{
    public static string Path(string vendor, int channel) => vendor switch
    {
        "dahua" => $"/cgi-bin/snapshot.cgi?channel={channel.ToString(CultureInfo.InvariantCulture)}",
        _ => $"/ISAPI/Streaming/channels/{channel.ToString(CultureInfo.InvariantCulture)}01/picture",
    };
}
