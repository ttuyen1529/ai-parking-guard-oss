using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Apg.Connectors.Discovery;

public sealed record DiscoveredDevice(IPAddress Address, IReadOnlyList<Uri> XAddrs, IReadOnlyList<string> Scopes);

/// <summary>WS-Discovery: gửi Probe multicast 239.255.255.250:3702, gom ProbeMatch (docs/tech/02 mục 2.4).</summary>
public static class WsDiscovery
{
    private static readonly IPEndPoint Multicast = new(IPAddress.Parse("239.255.255.250"), 3702);

    private static readonly XmlReaderSettings XmlSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    public static async Task<IReadOnlyList<DiscoveredDevice>> ProbeAsync(TimeSpan listen, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        var probe = Encoding.UTF8.GetBytes(ProbeMessage(Guid.NewGuid()));
        await udp.SendAsync(probe, Multicast, ct).ConfigureAwait(false);
        await Task.Delay(100, ct).ConfigureAwait(false);
        await udp.SendAsync(probe, Multicast, ct).ConfigureAwait(false); // UDP có thể rơi, gửi 2 lần

        var found = new Dictionary<IPAddress, DiscoveredDevice>();
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(listen);
        try
        {
            while (true)
            {
                var r = await udp.ReceiveAsync(window.Token).ConfigureAwait(false);
                if (ParseProbeMatch(r.RemoteEndPoint.Address, r.Buffer) is { } d)
                {
                    found[d.Address] = d;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // hết thời gian nghe
        }

        return [.. found.Values];
    }

    internal static string ProbeMessage(Guid id) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
        "<e:Envelope xmlns:e=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:w=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" " +
        "xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" xmlns:dn=\"http://www.onvif.org/ver10/network/wsdl\">" +
        $"<e:Header><w:MessageID>uuid:{id}</w:MessageID><w:To e:mustUnderstand=\"true\">urn:schemas-xmlsoap-org:ws:2005:04:discovery</w:To>" +
        "<w:Action e:mustUnderstand=\"true\">http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</w:Action></e:Header>" +
        "<e:Body><d:Probe><d:Types>dn:NetworkVideoTransmitter</d:Types></d:Probe></e:Body></e:Envelope>";

    internal static DiscoveredDevice? ParseProbeMatch(IPAddress from, byte[] payload)
    {
        try
        {
            using var ms = new MemoryStream(payload);
            using var xr = XmlReader.Create(ms, XmlSettings);
            var doc = XDocument.Load(xr);
            string? Text(string local) => doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, local, StringComparison.Ordinal))?.Value;

            var xaddrs = (Text("XAddrs") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => Uri.TryCreate(s, UriKind.Absolute, out var u) ? u : null)
                .OfType<Uri>()
                .ToList();
            if (xaddrs.Count == 0)
            {
                return null;
            }

            var scopes = (Text("Scopes") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            return new DiscoveredDevice(from, xaddrs, scopes);
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
