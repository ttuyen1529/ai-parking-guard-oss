using System.IO.Pipelines;
using Apg.Connectors.Hikvision;
using Apg.Connectors.Multipart;
using Apg.Core.Events;
using Microsoft.Extensions.Time.Testing;

namespace Apg.Connectors.Tests.Hikvision;

public sealed class HikvisionEventParserTests
{
    private static readonly DateTimeOffset Received = new(2026, 11, 21, 16, 14, 5, TimeSpan.Zero);

    [Fact]
    public async Task SyntheticAlertStream_MapsToNormalizedEvents()
    {
        var events = await ParseFixture();

        // JPEG bị bỏ qua: 8 phần, 7 sự kiện.
        Assert.Equal(7, events.Count);

        var hb = events[0];
        Assert.Equal(NvrEventKind.Heartbeat, hb.Kind);
        Assert.Equal(0, hb.Channel);

        var intrusion = events[1];
        Assert.Equal(NvrEventKind.Intrusion, intrusion.Kind);
        Assert.Equal(EventState.Pulse, intrusion.State);
        Assert.Equal(EventTarget.Human, intrusion.Target);
        Assert.Equal(2, intrusion.Channel);
        Assert.Equal("1", intrusion.RuleId);
        Assert.Equal(new DateTimeOffset(2026, 11, 21, 23, 14, 5, TimeSpan.FromHours(7)), intrusion.TsDevice);
        Assert.Equal(Received, intrusion.TsReceived);
        Assert.Equal("xml", intrusion.Raw.GetProperty("format").GetString());

        var line = events[4];
        Assert.Equal(NvrEventKind.LineCross, line.Kind);
        Assert.Equal(LineDirection.AToB, line.Direction);
        Assert.Equal(EventTarget.Vehicle, line.Target);

        Assert.Equal(NvrEventKind.Motion, events[5].Kind);
        Assert.Null(events[5].Direction);

        var json = events[6];
        Assert.Equal(NvrEventKind.RegionEnter, json.Kind);
        Assert.Equal(4, json.Channel);
        Assert.Equal("3", json.RuleId);
        Assert.Equal(EventTarget.Vehicle, json.Target);
        Assert.Equal("json", json.Raw.GetProperty("format").GetString());
    }

    [Fact]
    public async Task ThreeActivePosts_CoalesceIntoOneStart()
    {
        var time = new FakeTimeProvider(Received);
        var coalescer = new EventStateCoalescer(time);
        var intrusions = (await ParseFixture()).Where(e => e.Kind == NvrEventKind.Intrusion).ToList();
        Assert.Equal(3, intrusions.Count);

        var emitted = intrusions.SelectMany(coalescer.Observe).ToList();
        Assert.Equal(EventState.Start, Assert.Single(emitted).State);

        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(EventState.Stop, Assert.Single(coalescer.Sweep()).State);
    }

    [Theory]
    [InlineData("videoloss", "active", NvrEventKind.VideoLoss)]
    [InlineData("videoloss", "inactive", NvrEventKind.Heartbeat)]
    [InlineData("shelteralarm", "active", NvrEventKind.Tamper)]
    [InlineData("regionExiting", "active", NvrEventKind.RegionExit)]
    [InlineData("IO", "active", NvrEventKind.IoAlarm)]
    public void MapKind_CoversDocumentedTypes(string type, string state, NvrEventKind expected) =>
        Assert.Equal(expected, HikvisionEventParser.MapKind(type, state));

    [Fact]
    public void UnknownEventTypeAndXxe_AreRejectedSafely()
    {
        Assert.Null(HikvisionEventParser.MapKind("diskfull", "active"));

        var xxe = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><EventNotificationAlert><eventType>&e;</eventType></EventNotificationAlert>"u8.ToArray();
        Assert.ThrowsAny<System.Xml.XmlException>(() => HikvisionEventParser.Parse("nvr-1", xxe, "application/xml", Received));
    }

    private static async Task<List<NvrEvent>> ParseFixture()
    {
        var pipe = PipeReader.Create(new MemoryStream(Fixture.Bytes("hikvision/synthetic-alertstream.txt")));
        var events = new List<NvrEvent>();
        await foreach (var part in MultipartStreamReader.ReadPartsAsync(pipe, "boundary"))
        {
            if (HikvisionEventParser.Parse("nvr-1", part.Body.Span, part.ContentType, Received) is { } ev)
            {
                events.Add(ev);
            }
        }

        return events;
    }
}
