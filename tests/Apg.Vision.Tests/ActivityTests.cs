using Apg.Vision.Imaging;
using Apg.Vision.Video;

namespace Apg.Vision.Tests;

/// <summary>Chế độ nhàn/hoạt động và chuyển động rẻ (TUY-115, docs/tech/02 mục 2.7): logic thuần, chạy ở mọi CI.</summary>
public sealed class ActivityTests
{
    private static BgrImage Flat(byte v, int w = 640, int h = 360)
    {
        var img = new BgrImage(w, h);
        Array.Fill(img.Data, v);
        return img;
    }

    private static BgrImage WithBlock(byte bg, byte fg, int x0, int y0, int bw, int bh)
    {
        var img = Flat(bg);
        for (var y = y0; y < y0 + bh; y++)
        {
            for (var x = x0; x < x0 + bw; x++)
            {
                var o = (y * img.Width + x) * 3;
                img.Data[o] = img.Data[o + 1] = img.Data[o + 2] = fg;
            }
        }

        return img;
    }

    [Fact]
    public void Motion_ignores_static_scene_and_sensor_noise_but_sees_a_moving_block()
    {
        var m = new MotionDetector();
        Assert.False(m.Update(Flat(100))); // khung đầu chỉ khởi tạo nền
        Assert.False(m.Update(Flat(100)));
        Assert.False(m.Update(Flat(110))); // đổi sáng nhẹ toàn khung < ngưỡng điểm
        Assert.True(m.Update(WithBlock(100, 220, 300, 150, 40, 60))); // ~1% khung đổi mạnh
        Assert.True(m.LastChanged > 0.004);
    }

    [Fact]
    public void Motion_background_adapts_to_a_parked_object()
    {
        var m = new MotionDetector { Alpha = 0.2f };
        m.Update(Flat(100));
        var parked = WithBlock(100, 220, 300, 150, 40, 60);
        var seen = Enumerable.Range(0, 40).Select(_ => m.Update(parked)).ToList();
        Assert.True(seen[0]);
        Assert.False(seen[^1]); // xe đứng yên lâu thành nền, không giữ chế độ hoạt động mãi
    }

    [Fact]
    public void Gate_holds_after_motion_and_wakes_on_nvr_event()
    {
        var g = new ActivityGate { SampleEverySeconds = 1000 };
        Assert.True(g.ShouldInfer(0, motion: false)); // lượt lấy mẫu đầu tiên (3 s)
        Assert.True(g.ShouldInfer(2.9, false));
        Assert.False(g.ShouldInfer(3.1, false));
        Assert.False(g.ShouldInfer(30, false));

        Assert.True(g.ShouldInfer(31, motion: true));
        Assert.True(g.ShouldInfer(75.9, false)); // giữ 45 s sau chuyển động cuối
        Assert.False(g.ShouldInfer(76.1, false));

        g.Wake(80); // sự kiện đầu ghi
        Assert.True(g.ShouldInfer(124.9, false));
        Assert.False(g.ShouldInfer(125.1, false));
        g.Wake(130, seconds: 5);
        Assert.True(g.ShouldInfer(134.9, false));
        Assert.False(g.ShouldInfer(135.1, false));
        Assert.Equal(6, g.ActiveFrames);
        Assert.Equal(5, g.IdleFrames);
    }

    [Fact]
    public void Gate_periodic_sample_every_60_seconds()
    {
        var g = new ActivityGate();
        var active = Enumerable.Range(0, 1800).Select(i => (T: i / 6.0, A: g.ShouldInfer(i / 6.0, false))).Where(x => x.A).Select(x => x.T).ToList();
        // 0–3 s, 60–63 s, 120–123 s, 180–183 s, 240–243 s: mỗi lượt 18 khung ở 6 fps.
        Assert.Equal(5 * 18, active.Count);
        Assert.Contains(active, t => t is >= 120 and < 123);
        Assert.DoesNotContain(active, t => t is > 3.1 and < 59.9);
    }

    [Fact]
    public void Gate_always_active_for_run_mode()
    {
        var g = new ActivityGate { AlwaysActive = true };
        Assert.True(g.ShouldInfer(1000, false));
    }
}
