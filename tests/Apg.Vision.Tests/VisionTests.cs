using Apg.Core.Geometry;
using Apg.Vision.Detection;
using Apg.Vision.Imaging;
using Apg.Vision.Pipeline;
using Apg.Vision.Reference;
using Apg.Vision.Video;

namespace Apg.Vision.Tests;

/// <summary>Phần thuần C# (chạy ở mọi CI): resize/letterbox, hậu xử lý YOLOX, đọc .npz, layout.</summary>
public sealed class ImagingTests
{
    [Fact]
    public void Resize_Identity_KeepsPixels()
    {
        var img = Gradient(37, 23);
        var r = ImageOps.Resize(img, 37, 23);
        Assert.Equal(img.Data, r.Data);
    }

    [Fact]
    public void Resize_Constant_StaysConstant()
    {
        var img = new BgrImage(50, 40);
        Array.Fill(img.Data, (byte)200);
        var r = ImageOps.Resize(img, 17, 13);
        Assert.All(r.Data, b => Assert.Equal(200, b));
    }

    [Fact]
    public void Resize_Upscale2x_MatchesOpenCvBilinear()
    {
        // cv2.resize(np.array([[0, 100]], np.uint8), (4, 1), interpolation=cv2.INTER_LINEAR) == [[0, 25, 75, 100]]
        var img = new BgrImage(2, 1, [0, 0, 0, 100, 100, 100]);
        var r = ImageOps.Resize(img, 4, 1);
        Assert.Equal(new byte[] { 0, 25, 75, 100 }, r.Data.Where((_, i) => i % 3 == 0).ToArray());
    }

    [Fact]
    public void Letterbox_TopLeft_PadsWith114()
    {
        var img = Gradient(500, 375);
        var lb = new BgrImage(416, 416);
        var info = ImageOps.Letterbox(img, lb);
        Assert.Equal(416.0 / 500, info.Ratio, 12);
        Assert.Equal(416, info.NewW);
        Assert.Equal(312, info.NewH);
        Assert.Equal(114, lb.Data[(415 * lb.Stride) + 3]);
        Assert.NotEqual(114, lb.Data[(311 * lb.Stride) + 30]);
    }

    [Fact]
    public void Postprocess_ScoreIsObjTimesClass_NmsPerClass()
    {
        var raw = new float[YoloxDetector.Rows * YoloxDetector.Cols];
        void Row(int i, float cx, float cy, float w, float h, float obj, int cls, float p)
        {
            var o = i * YoloxDetector.Cols;
            raw[o] = cx;
            raw[o + 1] = cy;
            raw[o + 2] = w;
            raw[o + 3] = h;
            raw[o + 4] = obj;
            raw[o + 5 + cls] = p;
        }

        Row(0, 100, 100, 50, 50, 0.9f, 3, 0.9f);   // xe máy 0,81
        Row(1, 102, 101, 50, 50, 0.9f, 3, 0.8f);   // trùng, bị NMS bỏ
        Row(2, 102, 101, 50, 50, 0.9f, 0, 0.8f);   // người cùng chỗ: khác lớp, giữ
        Row(3, 300, 300, 40, 40, 0.5f, 3, 0.5f);   // 0,25 < 0,3: bỏ
        var dets = YoloxDetector.Postprocess(raw, 0.5, 0.3, 0.45);
        Assert.Equal(2, dets.Count);
        Assert.Equal(3, dets[0].ClassId);
        Assert.Equal(0.81, dets[0].Score, 5);
        Assert.Equal(150, dets[0].X1, 5); // (100 − 25) / 0,5
        Assert.Contains(dets, d => d.ClassId == 0);
    }

    [Fact]
    public void Npz_ReadsReferenceFile()
    {
        var path = Path.Combine(RepoRoot(), "research", "reference", "out", "000000574702.yolox.fp32.npz");
        var npz = Npz.Read(path);
        Assert.Equal(YoloxDetector.Cols, npz["values"].Shape[1]);
        Assert.Equal(npz["rows"].I32!.Length, npz["values"].Shape[0]);
    }

    [Fact]
    public void Layout_SynthSample_CalibratesAndMapsFootprint()
    {
        var l = VisionLayout.Load(Path.Combine(RepoRoot(), "src", "Apg.Vision", "samples", "synth-layout.json"));
        Assert.True(l.ReprojErrorM < 0.01);
        var g = l.ImageToGround.Apply(new Pt(480.0 / 960, 230.0 / 540));
        Assert.Equal(5.0, g.X, 2);
        Assert.Equal(3.625, g.Y, 2);
        Assert.Single(l.Camera.Slots);
        Assert.Single(l.Camera.DoorLines);
    }

    internal static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "ApgGuard.slnx")))
            {
                return d.FullName;
            }
        }

        throw new DirectoryNotFoundException("Không thấy gốc repo");
    }

    private static BgrImage Gradient(int w, int h)
    {
        var img = new BgrImage(w, h);
        for (var i = 0; i < img.Data.Length; i++)
        {
            img.Data[i] = (byte)((i * 7) % 251);
        }

        return img;
    }
}

/// <summary>
/// Cần mô hình (models/, sinh bằng research/), OpenVINO (API C) và ffmpeg; thiếu thì test tự bỏ qua (trả về sớm) để CI
/// không có máy học vẫn xanh. Chạy đầy đủ trên máy của đội: xem src/Apg.Vision/README.md.
/// </summary>
public sealed class NativeTests
{
    private static readonly string Repo = ImagingTests.RepoRoot();

    [Fact]
    public void Fp32_MatchesResearchReference()
    {
        if (!Ready(out var why))
        {
            Console.WriteLine($"bỏ qua: {why}");
            return;
        }

        var lines = ReferenceCheck.Run(Path.Combine(Repo, "research", "reference"), Path.Combine(Repo, "models"), Path.Combine(Repo, "research", "reference", "images"));
        var fp32 = lines.Where(l => l.Precision is "fp32" or "-" && l.Step is not "model").ToList();
        Assert.True(fp32.Count >= 16, ReferenceCheck.Format(lines));
        Assert.True(fp32.TrueForAll(l => l.Ok), ReferenceCheck.Format(lines));
    }

    [Theory]
    [InlineData("nguoi-la", true)]
    [InlineData("chu-lay", false)]
    public void SynthClip_VideoToAlert(string clip, bool expectAlert)
    {
        var path = Path.Combine(Repo, "research", "data", "clips", "synth", $"{clip}.mp4");
        if (!Ready(out var why) || !File.Exists(path))
        {
            Console.WriteLine($"bỏ qua: {why ?? "chưa có " + path + " (python -m datasets.synth_clip)"}");
            return;
        }

        var layout = VisionLayout.Load(Path.Combine(Repo, "src", "Apg.Vision", "samples", "synth-layout.json"));
        using var det = YoloxDetector.Open(Path.Combine(Repo, "models", "yolox-tiny-coco", "0.1.0-int8"));
        using var reid = Reid.OsnetEmbedder.Open(Path.Combine(Repo, "models", "osnet-x0_25-msmt17", "0.1.0-int8"));
        var pipe = new VisionPipeline(layout, 6, reid, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7)));
        var events = new List<VisionEvent>();
        using var src = new FfmpegFrameSource(path, 6);
        double last = 0;
        foreach (var f in src.Frames())
        {
            last = f.Pts.TotalSeconds;
            events.AddRange(pipe.OnFrame(last, f.Image, det.Detect(f.Image, YoloxDetector.PipelineClasses)));
        }

        events.AddRange(pipe.Drain(last + 1, 30));
        var log = string.Join('\n', events.Select(e => $"{e.At:0.0}s {e.Text}"));
        Assert.True(events.Count(e => e.Type is "ticket_opened") == 1, log);
        Assert.True(events.Count(e => e.Type is "departure") == 1, log);
        Assert.True(events.Any(e => e.Type is "alert") == expectAlert, log);
        if (!expectAlert)
        {
            // Phiếu đã đóng (chủ lấy xe): embedding chủ xe phải bị xóa khỏi RAM (TUY-127).
            Assert.True(events.Any(e => e.Type is "ticket_closed"), log);
            Assert.Equal(0, pipe.OwnerEmbeddingTickets);
        }
    }

    /// <summary>
    /// TUY-123: người lạ trong clip "nguoi-la" được đăng ký làm nhân viên đang trong ca (ảnh = crop người dắt xe lấy từ lần chạy đầu)
    /// thì lượt rời không còn báo, có lý do STAFF.taker_is_staff.
    /// </summary>
    [Fact]
    public void SynthClip_RegisteredStaffTakingTheBike_IsNotAlerted()
    {
        var path = Path.Combine(Repo, "research", "data", "clips", "synth", "nguoi-la.mp4");
        if (!Ready(out var why) || !File.Exists(path))
        {
            Console.WriteLine($"bỏ qua: {why ?? "chưa có " + path}");
            return;
        }

        var layout = VisionLayout.Load(Path.Combine(Repo, "src", "Apg.Vision", "samples", "synth-layout.json"));
        using var det = YoloxDetector.Open(Path.Combine(Repo, "models", "yolox-tiny-coco", "0.1.0-int8"));
        using var reid = Reid.OsnetEmbedder.Open(Path.Combine(Repo, "models", "osnet-x0_25-msmt17", "0.1.0-int8"));
        List<VisionEvent> Run(Dictionary<string, List<float[]>>? staff, List<Imaging.BgrImage> takers)
        {
            var pipe = new VisionPipeline(layout, 6, reid, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7)))
            {
                OnImage = (kind, _, img) =>
                {
                    if (kind is "taker")
                    {
                        takers.Add(img);
                    }
                },
            };
            if (staff is not null)
            {
                pipe.SetStaffGallery(staff);
            }

            var events = new List<VisionEvent>();
            using var src = new FfmpegFrameSource(path, 6);
            double last = 0;
            foreach (var f in src.Frames())
            {
                last = f.Pts.TotalSeconds;
                events.AddRange(pipe.OnFrame(last, f.Image, det.Detect(f.Image, YoloxDetector.PipelineClasses)));
            }

            events.AddRange(pipe.Drain(last + 1, 30));
            return events;
        }

        var crops = new List<Imaging.BgrImage>();
        var first = Run(null, crops);
        Assert.Contains(first, e => e.Type is "alert");
        var taker = Assert.Single(crops);

        var second = Run(new Dictionary<string, List<float[]>> { ["stf_1"] = [reid.Embed(taker)] }, []);
        Assert.DoesNotContain(second, e => e.Type is "alert");
        Assert.Contains("STAFF.taker_is_staff", Assert.Single(second, e => e.Type is "departure").Text, StringComparison.Ordinal);
    }

    private static bool Ready(out string? why)
    {
        why = null;
        if (!File.Exists(Path.Combine(Repo, "models", "yolox-tiny-coco", "0.1.0-fp32", "model.xml")))
        {
            why = "chưa có models/ (chạy research: export, quantize)";
        }
        else if (!FfmpegFrameSource.Available())
        {
            why = "không có ffmpeg";
        }
        else
        {
            try
            {
                _ = Inference.OpenVinoNativeBackend.Version();
            }
            catch (DllNotFoundException)
            {
                why = "không nạp được openvino_c (đặt APG_OPENVINO_LIB)";
            }
        }

        return why is null;
    }
}
