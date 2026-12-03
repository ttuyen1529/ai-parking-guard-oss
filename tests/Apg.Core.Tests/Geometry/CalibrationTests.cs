using Apg.Core.Geometry;

namespace Apg.Core.Tests.Geometry;

public sealed class CalibrationTests
{
    // Camera nhìn xiên xuống bãi: ô 2,4 m × 4 m, cạnh gần rộng hơn cạnh xa trong ảnh.
    private static readonly Pt[] Img = [new(0.2, 0.9), new(0.8, 0.9), new(0.65, 0.45), new(0.35, 0.45)];

    [Fact]
    public void Homography_MapsPointsExactly_AndInverseRoundTrips()
    {
        Pt[] ground = [new(0, 0), new(2.4, 0), new(2.4, 4), new(0, 4)];
        var h = Homography.FromPoints(Img, ground);
        for (var i = 0; i < 4; i++)
        {
            var p = h.Apply(Img[i]);
            Assert.Equal(ground[i].X, p.X, 9);
            Assert.Equal(ground[i].Y, p.Y, 9);
        }

        var inv = h.Inverse();
        var back = inv.Apply(h.Apply(new Pt(0.5, 0.7)));
        Assert.Equal(0.5, back.X, 9);
        Assert.Equal(0.7, back.Y, 9);
    }

    [Fact]
    public void Homography_PreservesPerspective_ImageMidpointIsNearerThanHalfDepth()
    {
        var c = Calibration.Compute(Img, 2.4, 4);
        // Phối cảnh nén phần xa: điểm giữa theo chiều dọc trong ảnh nằm gần camera hơn nửa chiều sâu thật.
        var mid = c.ImageToGround.Apply(new Pt(0.5, 0.675));
        Assert.InRange(mid.Y, 1.0, 1.9);
        Assert.Equal(1.2, mid.X, 6); // đối xứng
    }

    [Fact]
    public void Calibration_GoodQuality_WithGrid()
    {
        var c = Calibration.Compute(Img, 2.4, 4);
        Assert.Equal(CalibrationQuality.Good, c.Quality);
        Assert.Empty(c.Warnings);
        Assert.True(c.ReprojErrorM < 1e-6);
        Assert.True(c.GridImage.Count >= 8);
    }

    [Fact]
    public void Calibration_WarnsWhenNearAndFarSwapped()
    {
        Pt[] swapped = [new(0.35, 0.45), new(0.65, 0.45), new(0.8, 0.9), new(0.2, 0.9)];
        var c = Calibration.Compute(swapped, 2.4, 4);
        Assert.NotEmpty(c.Warnings);
        Assert.NotEqual(CalibrationQuality.Good, c.Quality);
    }

    [Fact]
    public void Calibration_RejectsDegenerateInput()
    {
        Assert.Throws<ArgumentException>(() => Calibration.Compute([new(0.1, 0.1), new(0.5, 0.5), new(0.9, 0.9), new(0.1, 0.9)], 2, 2));
        Assert.Throws<ArgumentException>(() => Calibration.Compute(Img, 0, 4));
        Assert.Throws<ArgumentException>(() => Homography.FromPoints([new(0, 0), new(1, 1), new(2, 2), new(3, 3)], [new(0, 0), new(1, 0), new(1, 1), new(0, 1)]));
    }
}
