using System.IO.Pipelines;
using System.Text;
using Apg.Connectors.Dahua;
using Apg.Connectors.Multipart;
using Apg.Core.Events;

namespace Apg.Connectors.Tests.Dahua;

public sealed class DahuaEventParserTests
{
    private static readonly DateTimeOffset Received = new(2026, 11, 21, 16, 14, 5, TimeSpan.Zero);

    [Fact]
    public async Task SyntheticAttachStream_MapsToNormalizedEvents()
    {
        var pipe = PipeReader.Create(new MemoryStream(Fixture.Bytes("dahua/synthetic-attach.txt")));
        var events = new List<NvrEvent>();
        await foreach (var part in MultipartStreamReader.ReadPartsAsync(pipe, "myboundary"))
        {
            if (DahuaEventParser.Parse("nvr-2", part.Body.Span, Received) is { } ev)
            {
                events.Add(ev);
            }
        }

        // NTPAdjustTime bị bỏ qua: 8 phần, 7 sự kiện.
        Assert.Equal(7, events.Count);
        Assert.Equal(NvrEventKind.Heartbeat, events[0].Kind);

        var start = events[1];
        Assert.Equal(NvrEventKind.LineCross, start.Kind);
        Assert.Equal(EventState.Start, start.State);
        Assert.Equal(1, start.Channel); // index 0 -> kênh 1
        Assert.Equal(EventTarget.Vehicle, start.Target); // Motor -> Vehicle
        Assert.Equal(LineDirection.AToB, start.Direction);
        Assert.Equal("2", start.RuleId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795349645), start.TsDevice);

        Assert.Equal(EventState.Stop, events[2].State);

        var region = events[3];
        Assert.Equal(NvrEventKind.RegionEnter, region.Kind);
        Assert.Equal(2, region.Channel);
        Assert.Equal(EventTarget.Human, region.Target);

        Assert.Equal((NvrEventKind.Motion, EventTarget.Human, 3), (events[4].Kind, events[4].Target, events[4].Channel));
        Assert.Equal((NvrEventKind.Motion, EventState.Stop), (events[5].Kind, events[5].State));
        Assert.Equal(NvrEventKind.Heartbeat, events[6].Kind);
    }

    [Fact]
    public void DataWithSemicolons_IsKeptWhole()
    {
        var body = "Code=CrossRegionDetection;action=Start;index=3;data={\"Name\":\"a;b\",\"Action\":\"Inside\"}"u8;
        var ev = DahuaEventParser.Parse("nvr-2", body, Received);
        Assert.NotNull(ev);
        Assert.Equal(NvrEventKind.Intrusion, ev.Kind);
        Assert.Equal("a;b", ev.RuleId);
        Assert.Equal(4, ev.Channel);
    }

    [Fact]
    public void MalformedData_StillParsesHeaderFields()
    {
        var ev = DahuaEventParser.Parse("nvr-2", Encoding.ASCII.GetBytes("Code=VideoLoss;action=Start;index=0;data={broken"), Received);
        Assert.NotNull(ev);
        Assert.Equal(NvrEventKind.VideoLoss, ev.Kind);
        Assert.Equal(EventTarget.Unknown, ev.Target);
    }
}
