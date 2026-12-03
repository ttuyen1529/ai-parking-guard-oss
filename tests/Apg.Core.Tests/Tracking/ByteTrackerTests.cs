using Apg.Core.Tracking;

namespace Apg.Core.Tests.Tracking;

public sealed class ByteTrackerTests
{
    private static Detection Box(double cx, double cy, double w = 60, double h = 120, double score = 0.9, int cls = 0) =>
        new(cx - (w / 2), cy - (h / 2), cx + (w / 2), cy + (h / 2), score, cls);

    [Fact]
    public void Hungarian_FindsMinimumCost_AndRespectsThreshold()
    {
        var c = new double[,] { { 0.9, 0.1, 0.5 }, { 0.2, 0.8, 0.6 } };
        var (m, ur, uc) = Hungarian.Solve(c, 0.8);
        Assert.Equal([(0, 1), (1, 0)], m);
        Assert.Empty(ur);
        Assert.Equal([2], uc);

        var (m2, ur2, _) = Hungarian.Solve(new double[,] { { 0.95 } }, 0.8);
        Assert.Empty(m2);
        Assert.Equal([0], ur2);
    }

    [Fact]
    public void TwoPeopleWalking_KeepStableIds()
    {
        var t = new ByteTracker(frameRate: 10);
        IReadOnlyList<TrackOut> outp = [];
        for (var f = 0; f < 30; f++)
        {
            outp = t.Update([Box(100 + (f * 5), 200), Box(400 - (f * 4), 220)]);
        }

        Assert.Equal(2, outp.Count);
        Assert.Equal([1, 2], outp.Select(o => o.TrackId).Order());
        var a = outp.Single(o => o.TrackId == 1);
        Assert.InRange((a.X1 + a.X2) / 2, 230, 260); // ~100 + 29×5 = 245
    }

    [Fact]
    public void NewTrack_NeedsSecondFrameToBeConfirmed_ExceptFirstFrame()
    {
        var t = new ByteTracker();
        Assert.Single(t.Update([Box(100, 100)])); // khung 1: kích hoạt ngay
        Assert.Single(t.Update([Box(102, 100), Box(500, 300)])); // người mới chưa xác nhận
        Assert.Equal(2, t.Update([Box(104, 100), Box(502, 300)]).Count);
    }

    [Fact]
    public void ShortOcclusion_RecoversSameId_ViaLowScoreAndLostPool()
    {
        var t = new ByteTracker(frameRate: 10);
        for (var f = 0; f < 10; f++)
        {
            t.Update([Box(100 + (f * 6), 200)]);
        }

        // Bị che 1 phần: điểm thấp (0,3) vẫn được tầng 2 giữ ID.
        var occ = t.Update([Box(160, 200, score: 0.3)]);
        Assert.Equal(1, Assert.Single(occ).TrackId);

        // Mất hẳn 5 khung rồi hiện lại đúng hướng đi: lấy lại ID cũ.
        for (var f = 0; f < 5; f++)
        {
            Assert.Empty(t.Update([]));
        }

        var back = t.Update([Box(196, 200)]);
        Assert.Equal(1, Assert.Single(back).TrackId);
    }

    [Fact]
    public void LostLongerThanBuffer_GetsNewId()
    {
        var t = new ByteTracker(frameRate: 10, trackBuffer: 30); // giữ 10 khung
        for (var f = 0; f < 5; f++)
        {
            t.Update([Box(100, 100)]);
        }

        for (var f = 0; f < 12; f++)
        {
            t.Update([]);
        }

        t.Update([Box(100, 100)]);
        var o = t.Update([Box(100, 100)]);
        Assert.Equal(2, Assert.Single(o).TrackId);
    }

    [Fact]
    public void LowScoreAlone_NeverStartsTrack()
    {
        var t = new ByteTracker();
        for (var f = 0; f < 5; f++)
        {
            Assert.Empty(t.Update([Box(100, 100, score: 0.4)]));
        }
    }
}
