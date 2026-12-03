using Apg.Core.Geometry;

namespace Apg.Core.Tests.Geometry;

public sealed class ZoneRulesTests
{
    private static List<Pt> Rect(double x, double y, double w, double h) => [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];

    [Fact]
    public void Polygon_AreaAndIntersection()
    {
        Assert.Equal(0.04, Polygon.Area(Rect(0.1, 0.1, 0.2, 0.2)), 9);
        Assert.Equal(0.01, Polygon.IntersectionArea(Rect(0, 0, 0.2, 0.2), Rect(0.1, 0.1, 0.2, 0.2)), 9);
        Assert.Equal(0, Polygon.IntersectionArea(Rect(0, 0, 0.1, 0.1), Rect(0.5, 0.5, 0.1, 0.1)), 9);
        // Chiều vẽ ngược (theo chiều kim đồng hồ) vẫn đúng.
        var cw = Rect(0.1, 0.1, 0.2, 0.2);
        cw.Reverse();
        Assert.Equal(0.01, Polygon.IntersectionArea(Rect(0, 0, 0.2, 0.2), cw), 9);
    }

    [Fact]
    public void Polygon_DetectsSelfIntersection()
    {
        Assert.True(Polygon.IsSimple(Rect(0, 0, 0.5, 0.5)));
        Assert.False(Polygon.IsSimple([new(0, 0), new(0.5, 0.5), new(0.5, 0), new(0, 0.5)])); // hình nơ
    }

    [Fact]
    public void Validate_AcceptsTypicalSetup()
    {
        var zones = new List<ZoneInput>
        {
            new("parking_area", "Bãi trước", Rect(0.05, 0.4, 0.9, 0.55), null, "1", null),
            new("slot", "A1", Rect(0.1, 0.5, 0.15, 0.3), null, null, 0),
            new("slot", "A2", Rect(0.26, 0.5, 0.15, 0.3), null, null, 0),
            new("exit_line", "Lối ra", [new(0.1, 0.95), new(0.9, 0.95)], "right", "2", null),
        };
        Assert.Empty(ZoneRules.Validate(zones));
    }

    [Fact]
    public void Validate_RejectsBadInput()
    {
        var p = ZoneRules.Validate(
        [
            new("exit_line", "x", [new(0.1, 0.1), new(0.9, 0.1)], null, null, null),
            new("slot", "b", [new(0.1, 0.1), new(1.2, 0.1), new(0.5, 0.5)], null, null, null),
            new("weird", null, Rect(0, 0, 0.2, 0.2), null, null, null),
            new("parking_area", null, [new(0, 0), new(0.1, 0.1)], null, null, null),
        ]);
        Assert.Equal(["line_needs_direction", "point_out_of_frame", "zone_kind_unknown", "polygon_needs_three_points"], p.Select(x => x.Code));
    }

    [Fact]
    public void Validate_SlotOverlapOver20Percent()
    {
        var ok = ZoneRules.Validate([new("slot", "A1", Rect(0, 0, 0.2, 0.2), null, null, null), new("slot", "A2", Rect(0.17, 0, 0.2, 0.2), null, null, null)]);
        Assert.Empty(ok); // chồng 15%
        var bad = ZoneRules.Validate([new("slot", "A1", Rect(0, 0, 0.2, 0.2), null, null, null), new("slot", "A2", Rect(0.1, 0, 0.2, 0.2), null, null, null)]);
        Assert.Equal("slots_overlap", Assert.Single(bad).Code);
    }
}
