using System.Net;
using System.Text;
using Apg.Connectors.Discovery;
using Apg.Connectors.Onvif;

namespace Apg.Connectors.Tests.Onvif;

public sealed class OnvifTests
{
    [Fact]
    public void PasswordDigest_MatchesWsUsernameTokenFormula()
    {
        // Giá trị kỳ vọng tính độc lập bằng Python: base64(sha1(nonce + created + password)).
        var nonce = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        Assert.Equal("k06Ga/QEFqnULpQQaIlOj6AwVCY=", OnvifSoap.PasswordDigest(nonce, "2026-11-22T08:00:00.000Z", "ABCDEF"));
    }

    [Fact]
    public void ProbeMatch_ExtractsXAddrsAndScopes()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <SOAP-ENV:Envelope xmlns:SOAP-ENV="http://www.w3.org/2003/05/soap-envelope" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery">
              <SOAP-ENV:Body><d:ProbeMatches><d:ProbeMatch>
                <d:Scopes>onvif://www.onvif.org/name/C6N onvif://www.onvif.org/hardware/CS-C6N</d:Scopes>
                <d:XAddrs>http://192.168.1.64/onvif/device_service http://[fe80::1]/onvif/device_service</d:XAddrs>
              </d:ProbeMatch></d:ProbeMatches></SOAP-ENV:Body>
            </SOAP-ENV:Envelope>
            """;
        var d = WsDiscovery.ParseProbeMatch(IPAddress.Parse("192.168.1.64"), Encoding.UTF8.GetBytes(xml));

        Assert.NotNull(d);
        Assert.Equal(2, d.XAddrs.Count);
        Assert.Contains("onvif://www.onvif.org/name/C6N", d.Scopes, StringComparer.Ordinal);
        Assert.Null(WsDiscovery.ParseProbeMatch(IPAddress.Loopback, "not xml"u8.ToArray()));
    }

    [Fact]
    public void ProbeMessage_IsWellFormedXml()
    {
        var doc = System.Xml.Linq.XDocument.Parse(WsDiscovery.ProbeMessage(Guid.Empty));
        Assert.Contains("NetworkVideoTransmitter", doc.ToString(), StringComparison.Ordinal);
    }
}
