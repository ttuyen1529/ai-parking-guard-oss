using System.Text.Json;
using Apg.Core.Events;
using Apg.Core.Geometry;
using Apg.Core.Parking;

namespace Apg.Core.Tests.Parking;

public sealed class DoorExitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 10, 0, 0, TimeSpan.FromHours(7));
    private static readonly DoorRule[] Rules = [new("cam_door", "3", LineDirection.AToB)];
    private int _ids;

    private DoorExitLedger New() => new(() => $"dx{++_ids}");

    private static NvrEvent Cross(double s, LineDirection? dir, string rule = "3", EventTarget target = EventTarget.Human) =>
        new("nvr", 2, NvrEventKind.LineCross, EventState.Start, target, rule, dir, null, T0.AddSeconds(s), default(JsonElement));

    [Fact]
    public void NvrLineCross_OutDirectionCounts_InDirectionAndVehiclesDoNot()
    {
        var l = New();
        Assert.NotNull(l.OnNvrEvent(Cross(0, LineDirection.AToB), "cam_door", Rules));
        Assert.Null(l.OnNvrEvent(Cross(1, LineDirection.AToB), "cam_door", Rules)); // lặp trong 2 s
        Assert.Null(l.OnNvrEvent(Cross(10, LineDirection.BToA), "cam_door", Rules)); // đi vào
        Assert.Null(l.OnNvrEvent(Cross(20, LineDirection.AToB, target: EventTarget.Vehicle), "cam_door", Rules));
        Assert.Null(l.OnNvrEvent(Cross(30, LineDirection.AToB, rule: "9"), "cam_door", Rules));
        Assert.Null(l.OnNvrEvent(Cross(40, LineDirection.AToB), "cam_other", Rules));
        Assert.Single(l.Exits);
    }

    [Fact]
    public void PersonTrackCrossingDoorLineOutward_Counts()
    {
        var l = New();
        var door = new ExitLine("door", new Pt(0, 0), new Pt(1.2, 0), OutIsRight: true); // ra ngoài = y dương
        Assert.Null(l.OnPersonTrack("cam_door", "p1", new Pt(0.6, -1), T0, door));
        Assert.Null(l.OnPersonTrack("cam_door", "p1", new Pt(0.6, -0.3), T0.AddSeconds(1), door));
        Assert.Equal("tracker", l.OnPersonTrack("cam_door", "p1", new Pt(0.6, 0.4), T0.AddSeconds(2), door)!.Source);
        // Đi vào thì không đếm.
        l.OnPersonTrack("cam_door", "p2", new Pt(0.3, 1), T0.AddSeconds(10), door);
        Assert.Null(l.OnPersonTrack("cam_door", "p2", new Pt(0.3, -0.5), T0.AddSeconds(11), door));
    }

    [Fact]
    public void Consume_EachExitExplainsOneDeparture_Within90s()
    {
        var l = New();
        l.OnNvrEvent(Cross(0, LineDirection.AToB), "cam_door", Rules);
        Assert.Equal(30, l.Consume(T0.AddSeconds(30), "dep1"));
        Assert.Null(l.Consume(T0.AddSeconds(40), "dep2")); // đã dùng cho dep1
        l.OnNvrEvent(Cross(100, LineDirection.AToB), "cam_door", Rules);
        Assert.Null(l.Consume(T0.AddSeconds(200), "dep3")); // quá 90 s
    }
}
