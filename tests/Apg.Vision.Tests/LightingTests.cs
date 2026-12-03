using Apg.Vision.Imaging;
using Apg.Vision.Video;

namespace Apg.Vision.Tests;

/// <summary>Nhận biết ngày / hồng ngoại cho chỉ số shadow mode (TUY-126).</summary>
public sealed class LightingTests
{
    private static BgrImage Solid(byte b, byte g, byte r)
    {
        var img = new BgrImage(160, 90);
        for (var i = 0; i < img.Data.Length; i += 3)
        {
            img.Data[i] = b;
            img.Data[i + 1] = g;
            img.Data[i + 2] = r;
        }

        return img;
    }

    [Fact]
    public void Gray_frames_are_ir_colour_frames_are_day()
    {
        Assert.Equal("ir", new LightingDetector().Update(Solid(120, 120, 120)));
        Assert.Equal("day", new LightingDetector().Update(Solid(60, 140, 90)));
    }

    [Fact]
    public void Switches_with_hysteresis_and_smoothing()
    {
        var d = new LightingDetector { Alpha = 0.5 };
        Assert.Equal("day", d.Update(Solid(60, 140, 90)));
        Assert.Equal("day", d.Update(Solid(120, 120, 120))); // một khung xám chưa đủ (làm mượt)
        for (var i = 0; i < 10; i++)
        {
            d.Update(Solid(120, 120, 120));
        }

        Assert.Equal("ir", d.Current);
        Assert.Equal("ir", d.Update(Solid(121, 124, 121))); // màu nhạt (lệch 3) vẫn trong vùng trễ, giữ IR
        for (var i = 0; i < 10; i++)
        {
            d.Update(Solid(60, 140, 90));
        }

        Assert.Equal("day", d.Current);
    }
}
