using System.Diagnostics;
using System.Globalization;
using Apg.Vision.Imaging;

namespace Apg.Vision.Video;

/// <summary>Một khung đọc được và thời điểm của nó tính từ đầu nguồn.</summary>
public sealed record Frame(long Index, TimeSpan Pts, BgrImage Image);

/// <summary>
/// Đọc khung BGR từ bất kỳ nguồn nào FFmpeg mở được (file .mp4/.avi/.mkv, ảnh, chuỗi ảnh, <c>rtsp://</c>) bằng tiến trình
/// <c>ffmpeg</c> xuất <c>rawvideo bgr24</c> ra stdout. Đổi từ clip sang camera Ezviz chỉ là đổi <see cref="Source"/>.
/// Lấy mẫu bằng bộ lọc <c>fps=</c>, nên thời điểm khung = chỉ số / fps (đúng cho file; với RTSP là xấp xỉ, tầng trên
/// dùng đồng hồ thật). Cần <c>ffmpeg</c> và <c>ffprobe</c> trên PATH hoặc biến <c>APG_FFMPEG</c> (thư mục chứa).
/// </summary>
public sealed class FfmpegFrameSource : IDisposable
{
    private Process? _proc;

    public FfmpegFrameSource(string source, double fps = 6, int? maxWidth = null, TimeSpan? start = null, TimeSpan? duration = null)
    {
        Source = source;
        Fps = fps;
        MaxWidth = maxWidth;
        Start = start;
        Duration = duration;
    }

    public string Source { get; }

    public double Fps { get; }

    public int? MaxWidth { get; }

    public TimeSpan? Start { get; }

    public TimeSpan? Duration { get; }

    /// <summary>
    /// Giải mã phần cứng (<c>-hwaccel</c>): "d3d11va" trên Windows (Intel Quick Sync), "auto", hoặc null/"none" = CPU.
    /// FFmpeg tự rơi về giải mã CPU nếu khởi tạo phần cứng lỗi (docs/tech/02 mục 2.7).
    /// </summary>
    public string? HwAccel { get; init; }

    /// <summary>Đọc file theo tốc độ thật (<c>-re</c>): thử chế độ trực tiếp và bộ đệm clip bằng file.</summary>
    public bool Realtime { get; init; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public static string Tool(string name)
    {
        var dir = Environment.GetEnvironmentVariable("APG_FFMPEG");
        if (!string.IsNullOrEmpty(dir))
        {
            return Path.Combine(dir, name);
        }

        foreach (var d in new[] { "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin" })
        {
            if (File.Exists(Path.Combine(d, name)))
            {
                return Path.Combine(d, name);
            }
        }

        return name; // để hệ tìm trên PATH (Windows: ffmpeg.exe)
    }

    public static bool Available()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Tool("ffmpeg"), "-hide_banner -version") { RedirectStandardOutput = true, UseShellExecute = false });
            p!.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Kích thước khung gốc qua ffprobe.</summary>
    public static (int W, int H) Probe(string source)
    {
        var psi = new ProcessStartInfo(Tool("ffprobe")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in RtspArgs(source))
        {
            psi.ArgumentList.Add(a);
        }

        foreach (var a in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0:s=x", source })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var line = p.StandardOutput.ReadToEnd().Trim().Split('\n')[0];
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        var parts = line.Split('x');
        if (p.ExitCode != 0 || parts.Length < 2)
        {
            throw new IOException($"ffprobe không đọc được {source}: {err.Trim()}");
        }

        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    public IEnumerable<Frame> Frames(CancellationToken ct = default)
    {
        var (w, h) = Probe(Source);
        if (MaxWidth is { } mw && w > mw)
        {
            h = (int)Math.Round(h * (double)mw / w / 2) * 2;
            w = mw;
        }

        Width = w;
        Height = h;
        var psi = new ProcessStartInfo(Tool("ffmpeg")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        args.AddRange(RtspArgs(Source));
        if (HwAccel is { Length: > 0 } hw && hw is not "none")
        {
            args.AddRange(["-hwaccel", hw]);
        }

        if (Realtime && RtspArgs(Source).Length == 0)
        {
            args.Add("-re");
        }

        if (Start is { } s)
        {
            args.AddRange(["-ss", s.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)]);
        }

        args.AddRange(["-i", Source]);
        if (Duration is { } d)
        {
            args.AddRange(["-t", d.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)]);
        }

        var vf = $"fps={Fps.ToString(CultureInfo.InvariantCulture)}";
        if (MaxWidth is not null)
        {
            vf += $",scale={w}:{h}:flags=bilinear";
        }

        args.AddRange(["-an", "-vf", vf, "-f", "rawvideo", "-pix_fmt", "bgr24", "pipe:1"]);
        args.ForEach(psi.ArgumentList.Add);
        _proc = Process.Start(psi) ?? throw new IOException("Không chạy được ffmpeg.");
        var stderr = _proc.StandardError.ReadToEndAsync(ct);
        var stdout = _proc.StandardOutput.BaseStream;
        var size = w * h * 3;
        long idx = 0;
        while (!ct.IsCancellationRequested)
        {
            var buf = new byte[size];
            var read = 0;
            while (read < size)
            {
                var n = stdout.Read(buf, read, size - read);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            if (read < size)
            {
                break;
            }

            yield return new Frame(idx, TimeSpan.FromSeconds(idx / Fps), new BgrImage(w, h, buf));
            idx++;
        }

        if (ct.IsCancellationRequested && !_proc.HasExited)
        {
            // Dừng giữa chừng: ffmpeg đang chặn ở ghi stdout mà không ai đọc, phải giết rồi mới chờ.
            _proc.Kill(entireProcessTree: true);
        }

        _proc.WaitForExit();
        if (_proc.ExitCode != 0 && !ct.IsCancellationRequested)
        {
            throw new IOException($"ffmpeg dừng với mã {_proc.ExitCode}: {stderr.Result.Trim()}");
        }
    }

    /// <summary>Đọc một ảnh (jpg/png) thành BGR qua ffmpeg, dùng cho đối chiếu tham chiếu.</summary>
    public static BgrImage ReadImage(string path)
    {
        using var src = new FfmpegFrameSource(path, fps: 1);
        var psiFrames = src.FramesRaw();
        return psiFrames;
    }

    private BgrImage FramesRaw()
    {
        var (w, h) = Probe(Source);
        var psi = new ProcessStartInfo(Tool("ffmpeg")) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-i", Source, "-frames:v", "1", "-sws_flags", "accurate_rnd+full_chroma_int+bitexact", "-f", "rawvideo", "-pix_fmt", "bgr24", "pipe:1" })
        {
            psi.ArgumentList.Add(a);
        }

        _proc = Process.Start(psi)!;
        var ms = new MemoryStream();
        _proc.StandardOutput.BaseStream.CopyTo(ms);
        _proc.WaitForExit();
        if (ms.Length < w * h * 3)
        {
            throw new IOException($"ffmpeg không giải mã được {Source}: {_proc.StandardError.ReadToEnd()}");
        }

        return new BgrImage(w, h, ms.ToArray());
    }

    private static string[] RtspArgs(string source) =>
        source.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ? ["-rtsp_transport", "tcp"] : [];

    public void Dispose()
    {
        if (_proc is { HasExited: false })
        {
            try
            {
                _proc.Kill();
            }
            catch (InvalidOperationException)
            {
            }
        }

        _proc?.Dispose();
    }
}
