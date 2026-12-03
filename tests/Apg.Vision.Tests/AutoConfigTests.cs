using Apg.Vision.Detection;
using Apg.Vision.Inference;

namespace Apg.Vision.Tests;

/// <summary>Chọn cấu hình lúc cài (TUY-117): logic thuần, số đo lấy gần đúng FINDINGS 21–23/11/2026.</summary>
public sealed class AutoConfigTests
{
    private static Measurement M(string dev, string model, double p95, double f1 = 1, double? reid = 3, double? cos = 0.99) =>
        new(new Candidate(dev, model), p95 * 0.8, p95, f1, reid, cos);

    [Fact]
    public void Candidates_include_gpu_and_npu_only_when_present_and_never_npu_int8()
    {
        Assert.Equal(["CPU int8", "CPU fp32"], Candidate.For(["CPU"]).Select(c => c.Label));
        var all = Candidate.For(["CPU", "GPU.0", "NPU"]).Select(c => c.Label).ToList();
        Assert.Contains("GPU fp32", all);
        Assert.Contains("NPU fp32", all);
        Assert.DoesNotContain("NPU int8", all);
    }

    [Fact]
    public void Picks_igpu_over_cpu_int8_when_faster_and_accurate()
    {
        // Core Ultra 5: iGPU FP16 ~5 ms, CPU INT8 ~20 ms.
        var cfg = ConfigSelector.Select([M("CPU", "int8", 26), M("CPU", "fp32", 88), M("GPU", "fp32", 4.8)]);
        Assert.Equal("vision", cfg.Mode);
        Assert.Equal("GPU", cfg.Detector!.Device);
        Assert.Equal(6, cfg.Fps);
        Assert.True(cfg.ReidEnabled);
        Assert.True(cfg.MaxCameras > 10);
    }

    [Fact]
    public void Fast_but_wrong_combination_is_rejected()
    {
        // Kiểu lỗi ORT + OpenVINO EP INT8 trên CPU: nhanh nhưng 1/5 khớp.
        var cfg = ConfigSelector.Select([M("CPU", "int8", 20, f1: 0.2), M("CPU", "fp32", 60)]);
        Assert.Equal("fp32", cfg.Detector!.Model);
        Assert.Contains(cfg.Notes, n => n.Contains("CPU int8", StringComparison.Ordinal));
    }

    [Fact]
    public void Lowers_fps_before_giving_up()
    {
        // CPU 35% = 350 ms/s; mỗi khung 70 + 0,5 × 10 = 75 ms → 6 fps 450, 5 fps 375, 4 fps 300 ms: hạ xuống 4 fps, giữ ReID.
        var cfg = ConfigSelector.Select([M("CPU", "int8", 70, reid: 10)]);
        Assert.Equal("vision", cfg.Mode);
        Assert.Equal(4, cfg.Fps);
        Assert.True(cfg.ReidEnabled);
        Assert.Equal(1, cfg.MaxCameras);
    }

    [Fact]
    public void Reid_is_disabled_when_no_combination_matches_baseline()
    {
        var cfg = ConfigSelector.Select([M("CPU", "int8", 20, cos: 0.8)]);
        Assert.Equal("vision", cfg.Mode);
        Assert.False(cfg.ReidEnabled);
        Assert.Contains(cfg.Notes, n => n.Contains("ReID", StringComparison.Ordinal));
    }

    [Fact]
    public void Falls_back_to_events_only_when_nothing_fits()
    {
        var cfg = ConfigSelector.Select([M("CPU", "int8", 130), M("CPU", "fp32", 0, f1: 0) with { Error = "biên dịch lỗi" }]);
        Assert.Equal("events_only", cfg.Mode);
        Assert.Null(cfg.Detector);
        Assert.Contains(cfg.Notes, n => n.Contains("lỗi", StringComparison.Ordinal));
    }

    [Fact]
    public void Requested_camera_count_drives_choice()
    {
        // 4 camera trên CPU INT8: mỗi khung 20 + 0,5 × 3 = 21,5 ms; 6 fps cần 516, 5 fps 430, 4 fps 344 ≤ 350 ms.
        var cfg = ConfigSelector.Select([M("CPU", "int8", 20, reid: 3)], new SelectOptions { Cameras = 4 });
        Assert.Equal(4, cfg.Fps);
        Assert.True(cfg.ReidEnabled);
        Assert.True(cfg.MaxCameras >= 4);
    }

    [Fact]
    public void Reid_on_other_device_is_preferred_to_share_load()
    {
        var cfg = ConfigSelector.Select([M("CPU", "int8", 20, reid: 2.2), M("GPU", "fp32", 5, reid: 4)]);
        Assert.Equal("GPU", cfg.Detector!.Device);
        Assert.Equal("CPU", cfg.Reid!.Device);
    }

    [Fact]
    public void Matched_counts_same_class_overlapping_boxes_once()
    {
        var r = new[] { new Det(0, 0.9, 0, 0, 100, 200, 0), new Det(3, 0.8, 200, 0, 300, 100, 1) };
        var g = new[] { new Det(0, 0.88, 2, 1, 101, 199, 0), new Det(0, 0.87, 1, 0, 100, 200, 2), new Det(2, 0.8, 200, 0, 300, 100, 3) };
        Assert.Equal(1, AutoConfigRunner.Matched(r, g));
    }
}
