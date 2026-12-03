using Apg.Connectors.Hikvision;

namespace Apg.Connectors.Tests.Hikvision;

public sealed class HikvisionRegionReaderTests
{
    [Fact]
    public void FieldDetection_FlipsYAndSkipsEmptyRegions()
    {
        var r = Assert.Single(HikvisionRegionReader.ParseField(System.Text.Encoding.UTF8.GetString(Fixture.Bytes("hikvision/synthetic-fielddetection.xml"))));
        Assert.Equal(("intrusion", "1"), (r.Kind, r.RuleId));
        Assert.Equal(4, r.Points.Count);
        Assert.Equal(0.08, r.Points[0].X, 6);
        Assert.Equal(0.45, r.Points[0].Y, 6); // 550 tính từ dưới → 0,45 tính từ trên
        Assert.Equal(0.92, r.Points[3].Y, 6);
    }

    [Fact]
    public void LineDetection_ReadsEnabledLinesWithDirection()
    {
        var l = Assert.Single(HikvisionRegionReader.ParseLine(System.Text.Encoding.UTF8.GetString(Fixture.Bytes("hikvision/synthetic-linedetection.xml"))));
        Assert.Equal(("line", "2", "left-right"), (l.Kind, l.RuleId, l.Direction));
        Assert.Equal(0.96, l.Points[0].Y, 6);
    }

    [Fact]
    public void GarbageOrDtd_ReturnsEmpty()
    {
        Assert.Empty(HikvisionRegionReader.ParseField("not xml"));
        Assert.Empty(HikvisionRegionReader.ParseLine("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e \"a\">]><LineDetection>&e;</LineDetection>"));
    }
}
