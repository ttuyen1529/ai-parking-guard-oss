using System.Net;
using System.Text;
using System.Xml.Linq;
using Apg.Connectors.Onvif;
using Apg.Connectors.Streaming;
using Apg.Core.Events;

namespace Apg.Connectors.Tests.Onvif;

/// <summary>TUY-109: sự kiện ONVIF PullPoint (fixture tự dựng theo chuẩn, chưa có bản ghi thật).</summary>
public sealed class OnvifEventsTests
{
    private static readonly Dictionary<string, int> Channels = new(StringComparer.Ordinal)
    {
        ["VideoSourceToken_1"] = 1,
        ["VideoSource_1"] = 1,
        ["VideoSourceToken_2"] = 2,
        ["VideoSource_2"] = 2,
    };

    private static XDocument Doc(string rel) => XDocument.Parse(Encoding.UTF8.GetString(Fixture.Bytes(rel)));

    [Fact]
    public void PullMessages_parses_topics_sources_and_data()
    {
        var list = OnvifEventsXml.ParsePull(Doc("onvif/synthetic-pullmessages.xml"));
        Assert.Equal(4, list.Count);
        Assert.Equal("RuleEngine/CellMotionDetector/Motion", list[0].Topic);
        Assert.Equal("Initialized", list[0].PropertyOperation);
        Assert.Equal("VideoSourceToken_2", list[1].Source["VideoSourceConfigurationToken"]);
        Assert.Equal("true", list[1].Data["IsMotion"]);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 3, 0, 3, TimeSpan.Zero), list[1].UtcTime);
    }

    [Fact]
    public void Mapper_turns_motion_and_field_detection_into_events_and_skips_the_rest()
    {
        var now = DateTimeOffset.UtcNow;
        var evs = OnvifEventsXml.ParsePull(Doc("onvif/synthetic-pullmessages.xml"))
            .Select(n => OnvifEventMapper.Map("dev_o", n, Channels, now)).ToList();
        Assert.Null(evs[0]); // Initialized + không chuyển động: trạng thái ban đầu, bỏ
        Assert.Equal((NvrEventKind.Motion, EventState.Start, 2, "MyMotionDetectorRule"), (evs[1]!.Kind, evs[1]!.State, evs[1]!.Channel, evs[1]!.RuleId));
        Assert.Equal((NvrEventKind.Intrusion, EventState.Start, 1), (evs[2]!.Kind, evs[2]!.State, evs[2]!.Channel));
        Assert.Null(evs[3]); // DigitalInput: chưa dùng
        Assert.Equal("dev_o", evs[1]!.DeviceId);
        Assert.Equal("RuleEngine/CellMotionDetector/Motion", evs[1]!.Raw.GetProperty("topic").GetString());
    }

    [Fact]
    public void Topic_prefixes_are_stripped_per_segment()
    {
        Assert.Equal("RuleEngine/LineDetector/Crossed", OnvifEventsXml.StripPrefixes("tns1:RuleEngine/tnsaxis:LineDetector/Crossed"));
        var line = new OnvifNotification("RuleEngine/LineDetector/Crossed", null, "Changed",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["VideoSourceConfigurationToken"] = "VideoSource_2" }, new Dictionary<string, string>(StringComparer.Ordinal));
        var ev = OnvifEventMapper.Map("d", line, Channels, DateTimeOffset.UtcNow)!;
        Assert.Equal((NvrEventKind.LineCross, EventState.Pulse, 2), (ev.Kind, ev.State, ev.Channel));
    }

    [Fact]
    public void Create_response_gives_absolute_subscription_address()
    {
        const string xml = """
            <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:tev="http://www.onvif.org/ver10/events/wsdl" xmlns:wsa="http://www.w3.org/2005/08/addressing" xmlns:wsnt="http://docs.oasis-open.org/wsn/b-2">
              <s:Body><tev:CreatePullPointSubscriptionResponse>
                <tev:SubscriptionReference><wsa:Address>/onvif/Subscription?Idx=3</wsa:Address></tev:SubscriptionReference>
                <wsnt:TerminationTime>2026-11-23T03:01:00Z</wsnt:TerminationTime>
              </tev:CreatePullPointSubscriptionResponse></s:Body></s:Envelope>
            """;
        var sub = OnvifEventsXml.ParseCreate(XDocument.Parse(xml), new Uri("http://192.168.1.70:8080/"));
        Assert.Equal("http://192.168.1.70:8080/onvif/Subscription?Idx=3", sub.Address.ToString());
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 3, 1, 0, TimeSpan.Zero), sub.TerminationTime);
    }

    [Fact]
    public async Task Stream_stops_after_repeated_not_authorized_faults()
    {
        const string fault = """
            <s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:ter="http://www.onvif.org/ver10/error"><s:Body><s:Fault>
              <s:Code><s:Value>s:Sender</s:Value><s:Subcode><s:Value>ter:NotAuthorized</s:Value></s:Subcode></s:Code>
              <s:Reason><s:Text xml:lang="en">Sender not Authorized</s:Text></s:Reason></s:Fault></s:Body></s:Envelope>
            """;
        using var http = new HttpClient(new Stub(() => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(fault, Encoding.UTF8, "application/soap+xml") }))
        { BaseAddress = new Uri("http://cam.local/") };
        var statuses = new List<StreamStatus>();
        var opts = new EventStreamOptions { Backoff = [TimeSpan.FromMilliseconds(10)] };
        var sub = new OnvifPullPointEvents(new OnvifSoap(http, "apg", "sai"), "dev_o", opts, onStatus: s => statuses.Add(s.Status));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await foreach (var _ in sub.EventsAsync(cts.Token))
        {
        }

        Assert.Equal(StreamStatus.AuthFailed, statuses[^1]);
        Assert.False(cts.IsCancellationRequested);
    }

    private sealed class Stub(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond());
    }
}
