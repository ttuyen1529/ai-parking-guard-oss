using System.Diagnostics;
using System.Globalization;
using Apg.Vision.Imaging;
using Apg.Vision.Video;

namespace Apg.Vision.Tests;

/// <summary>Bộ đệm vòng và cắt clip bằng remux (TUY-115). Cần ffmpeg; không có thì bỏ qua như các test native khác.</summary>
public sealed class ClipRecorderTests
{
    [Fact]
    public void Ring_buffer_cuts_a_clip_of_the_requested_window_without_reencoding()
    {
        if (!FfmpegFrameSource.Available())
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "apg-clip-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            // Nguồn 10 s, khung khóa mỗi 1 s, bộ mã mpeg2video có trong mọi bản ffmpeg (kể cả LGPL).
            var src = Path.Combine(dir, "src.ts");
            Run("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x180:rate=25", "-t", "10",
                "-c:v", "mpeg2video", "-g", "25", src);

            using var rec = new ClipRecorder(src, Path.Combine(dir, "rec"), realtime: true) { SegmentSeconds = 1, Segments = 20 };
            var start = DateTimeOffset.UtcNow;
            rec.Start();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (rec.Running && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(200);
            }

            var outPath = Path.Combine(dir, "clip.mp4");
            var n = rec.Cut(start.AddSeconds(3), start.AddSeconds(7), outPath);
            Assert.InRange(n, 3, 7);
            var dur = double.Parse(Run("ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", outPath).Trim(), CultureInfo.InvariantCulture);
            Assert.InRange(dur, 3, 8.5);
            Assert.Equal(0, rec.Cut(start.AddMinutes(10), start.AddMinutes(11), Path.Combine(dir, "none.mp4")));
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void Privacy_mask_blacks_out_region_in_frames_and_in_reencoded_clip()
    {
        // Che nửa trái khung.
        var mask = new PrivacyMask([[new(0, 0), new(0.5, 0), new(0.5, 1), new(0, 1)]]);
        var img = new BgrImage(8, 4);
        Array.Fill(img.Data, (byte)200);
        mask.Apply(img);
        Assert.Equal(0, img.Data[(1 * 8 + 1) * 3]);
        Assert.Equal(200, img.Data[(1 * 8 + 6) * 3]);
        var rgba = mask.ToRgbaOverlay(8, 4);
        Assert.Equal(255, rgba[((2 * 8) + 0) * 4 + 3]);
        Assert.Equal(0, rgba[((2 * 8) + 7) * 4 + 3]);
        Assert.True(new PrivacyMask([]).IsEmpty);

        if (!FfmpegFrameSource.Available())
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "apg-mask-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(dir, "src.ts");
            Run("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "color=c=white:size=320x180:rate=25", "-t", "6",
                "-c:v", "mpeg2video", "-g", "25", "-q:v", "2", src);
            using var rec = new ClipRecorder(src, Path.Combine(dir, "rec"), realtime: true) { SegmentSeconds = 1, Mask = mask };
            var start = DateTimeOffset.UtcNow;
            rec.Start();
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (rec.Running && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(200);
            }

            var clip = Path.Combine(dir, "clip.mp4");
            Assert.True(rec.Cut(start, start.AddSeconds(6), clip) > 0);
            Assert.NotNull(rec.LastEncoder);

            // Khung đầu của clip: trái đen (đã che), phải trắng.
            var frame = Path.Combine(dir, "f.png");
            Run("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", clip, "-frames:v", "1", frame);
            var px = FfmpegFrameSource.ReadImage(frame);
            Assert.True(px.Data[((90 * px.Width) + 40) * 3] < 40, "vùng che phải đen");
            Assert.True(px.Data[((90 * px.Width) + 280) * 3] > 200, "ngoài vùng che giữ nguyên");
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static string Run(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(FfmpegFrameSource.Tool(tool)) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err);
        return stdout.Result;
    }
}
