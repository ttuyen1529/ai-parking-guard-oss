using System.Diagnostics;
using System.Globalization;

namespace Apg.Vision.Video;

/// <summary>
/// Bộ đệm trước sự kiện (docs/tech/02 mục 2.7): một tiến trình <c>ffmpeg</c> chép nguyên gói tin (<c>-c copy</c>, không giải mã)
/// thành các đoạn MPEG-TS 2 s quay vòng (<see cref="Segments"/> đoạn ≈ 24 s), rồi cắt clip bằng nối đoạn và remux sang MP4,
/// không mã hóa lại. Thời điểm của đoạn lấy theo giờ ghi file (đoạn đóng khi đoạn sau bắt đầu).
/// Camera có <see cref="Mask"/>: giải mã, phủ vùng che đen rồi mã hóa lại bằng bộ mã có trong bản FFmpeg LGPL
/// (<c>h264_mf</c> Media Foundation, <c>h264_qsv</c>, rồi <c>libopenh264</c>, cuối cùng <c>mpeg4</c>), không bao giờ remux nguyên.
/// </summary>
public sealed class ClipRecorder : IDisposable
{
    private readonly string _ringDir;
    private Process? _proc;

    public ClipRecorder(string source, string dir, bool realtime)
    {
        Source = source;
        Dir = dir;
        Realtime = realtime;
        _ringDir = Path.Combine(dir, "ring");
    }

    public string Source { get; }

    public string Dir { get; }

    /// <summary>Đọc file theo tốc độ thật (<c>-re</c>), để bộ đệm khớp đồng hồ khi thử bằng clip.</summary>
    public bool Realtime { get; }

    public double SegmentSeconds { get; init; } = 2;

    public int Segments { get; init; } = 12;

    /// <summary>Vùng che riêng tư; null hoặc rỗng thì cắt clip bằng remux.</summary>
    public Imaging.PrivacyMask? Mask { get; init; }

    /// <summary>Thứ tự thử bộ mã khi phải mã hóa lại (che riêng tư). Bộ mã chạy được đầu tiên được nhớ lại.</summary>
    public IReadOnlyList<string> Encoders { get; init; } = ["h264_mf", "h264_qsv", "libopenh264", "mpeg4"];

    /// <summary>Bộ mã đã dùng cho clip gần nhất (null nếu remux).</summary>
    public string? LastEncoder { get; private set; }

    private string? _goodEncoder;

    public bool Running => _proc is { HasExited: false };

    public void Start()
    {
        Directory.CreateDirectory(_ringDir);
        foreach (var f in Directory.EnumerateFiles(_ringDir, "seg*.ts"))
        {
            File.Delete(f);
        }

        var psi = new ProcessStartInfo(FfmpegFrameSource.Tool("ffmpeg")) { RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        if (Source.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(["-rtsp_transport", "tcp"]);
        }
        else if (Realtime)
        {
            args.Add("-re");
        }

        args.AddRange(["-i", Source, "-map", "0:v:0", "-c", "copy", "-f", "segment",
            "-segment_time", SegmentSeconds.ToString(CultureInfo.InvariantCulture), "-segment_wrap", Segments.ToString(CultureInfo.InvariantCulture),
            "-reset_timestamps", "1", Path.Combine(_ringDir, "seg%03d.ts")]);
        args.ForEach(psi.ArgumentList.Add);
        _proc = Process.Start(psi) ?? throw new IOException("Không chạy được ffmpeg cho bộ đệm clip.");
        _ = _proc.StandardError.ReadToEndAsync();
    }

    /// <summary>Các đoạn có nội dung giao với [from, to], theo thứ tự thời gian. Đoạn i phủ khoảng [giờ ghi − độ dài đoạn, giờ ghi].</summary>
    public IReadOnlyList<string> SegmentsFor(DateTime fromUtc, DateTime toUtc)
    {
        if (!Directory.Exists(_ringDir))
        {
            return [];
        }

        // Đoạn chỉ cắt được ở khung khóa, nên dài bằng GOP của camera (có thể > SegmentSeconds): đoạn i phủ
        // (giờ ghi của đoạn trước, giờ ghi của nó]. Đoạn đầu tiên coi như dài SegmentSeconds.
        var files = new DirectoryInfo(_ringDir).EnumerateFiles("seg*.ts").Where(f => f.Length > 0).OrderBy(f => f.LastWriteTimeUtc).ToList();
        var result = new List<string>();
        for (var i = 0; i < files.Count; i++)
        {
            var end = files[i].LastWriteTimeUtc;
            var start = i > 0 ? files[i - 1].LastWriteTimeUtc : end - TimeSpan.FromSeconds(SegmentSeconds);
            if (end > fromUtc && start < toUtc)
            {
                result.Add(files[i].FullName);
            }
        }

        return result;
    }

    /// <summary>
    /// Cắt clip [from, to] (giờ thật) ra <paramref name="outPath"/> (MP4). Gọi sau <paramref name="to"/> để đoạn cuối đã ghi xong.
    /// Trả số đoạn đã nối; 0 nếu bộ đệm không có gì trong khoảng đó.
    /// </summary>
    public int Cut(DateTimeOffset from, DateTimeOffset to, string outPath)
    {
        // Chép đoạn ra chỗ riêng trước: ffmpeg của bộ đệm có thể ghi đè đoạn cũ trong lúc đang nối.
        var segs = SegmentsFor(from.UtcDateTime, to.UtcDateTime);
        if (segs.Count == 0)
        {
            return 0;
        }

        var work = Path.Combine(Dir, "work", Path.GetFileNameWithoutExtension(outPath));
        Directory.CreateDirectory(work);
        try
        {
            var copies = segs.Select((s, i) =>
            {
                var dst = Path.Combine(work, $"{i:000}.ts");
                File.Copy(s, dst, overwrite: true);
                return dst;
            }).ToList();
            var list = Path.Combine(work, "list.txt");
            File.WriteAllLines(list, copies.Select(c => $"file '{c.Replace("\\", "/", StringComparison.Ordinal).Replace("'", "'\\''", StringComparison.Ordinal)}'"));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            if (Mask is not { IsEmpty: false } mask)
            {
                LastEncoder = null;
                Ffmpeg(["-f", "concat", "-safe", "0", "-i", list, "-c", "copy", "-movflags", "+faststart", outPath]);
                return segs.Count;
            }

            // Che riêng tư: phủ ảnh RGBA (đen đặc ở vùng che) cùng kích thước luồng gốc, mã hóa lại.
            var (w, h) = FfmpegFrameSource.Probe(copies[0]);
            var overlay = Path.Combine(work, "mask.rgba");
            File.WriteAllBytes(overlay, mask.ToRgbaOverlay(w, h));
            string? lastErr = null;
            foreach (var enc in _goodEncoder is { } g ? [g] : Encoders)
            {
                try
                {
                    Ffmpeg(["-f", "concat", "-safe", "0", "-i", list, "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{w}x{h}", "-i", overlay,
                        "-filter_complex", "[0:v][1:v]overlay=0:0:format=auto,format=yuv420p", "-an", "-c:v", enc, "-b:v", "1500k", "-movflags", "+faststart", outPath]);
                    _goodEncoder = enc;
                    LastEncoder = enc;
                    return segs.Count;
                }
                catch (IOException e)
                {
                    lastErr = e.Message;
                }
            }

            throw new IOException($"Không mã hóa lại được clip có che riêng tư ({string.Join(", ", Encoders)}): {lastErr}");
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // dọn sau
            }
        }
    }

    private static readonly string[] CommonArgs = ["-hide_banner", "-loglevel", "error", "-nostdin", "-y"];

    private static void Ffmpeg(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(FfmpegFrameSource.Tool("ffmpeg")) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in CommonArgs.Concat(args))
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 || !File.Exists(psi.ArgumentList[^1]))
        {
            throw new IOException($"ffmpeg không cắt được clip: {err.Trim()}");
        }
    }

    public void Dispose()
    {
        if (_proc is { HasExited: false })
        {
            try
            {
                _proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        }

        _proc?.Dispose();
    }
}
