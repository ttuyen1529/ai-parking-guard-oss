using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Apg.Vision.Detection;
using Apg.Vision.Pipeline;
using Apg.Vision.Reid;
using Apg.Vision.Video;

namespace Apg.Vision;

/// <summary><c>apg-vision run</c>: một nguồn (file hoặc RTSP) qua toàn chuỗi, in và ghi sự kiện.</summary>
internal static class VisionRunner
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static int Run(Cli o, string repo)
    {
        var source = o.Get("source") ?? throw new ArgumentException("Thiếu --source", nameof(o));
        var layoutPath = o.Get("layout") ?? throw new ArgumentException("Thiếu --layout", nameof(o));
        var fps = o.Get("fps", 6.0);
        var prec = o.Get("model", "int8");
        var device = o.Get("device", "CPU");
        string? reidDevice = null, reidPrec = null;
        var noReid = o.Has("no-reid");
        if (o.Get("config") is { } cfgPath)
        {
            // vision-config.json của `autoconfig`: thiết bị/mô hình/fps/ReID đã chọn; tham số dòng lệnh vẫn thắng.
            var cfg = JsonDocument.Parse(File.ReadAllText(cfgPath)).RootElement.GetProperty("config");
            if (cfg.GetProperty("mode").GetString() is not "vision")
            {
                Console.WriteLine($"{cfgPath}: máy này chỉ chạy chế độ sự kiện đầu ghi (events_only), không chạy apg-vision.");
                return 3;
            }

            var d = cfg.GetProperty("detector");
            device = o.Get("device", d.GetProperty("device").GetString()!);
            prec = o.Get("model", d.GetProperty("model").GetString()!);
            fps = o.Get("fps", cfg.GetProperty("fps").GetDouble());
            noReid |= !cfg.GetProperty("reid_enabled").GetBoolean();
            if (cfg.GetProperty("reid") is { ValueKind: JsonValueKind.Object } r)
            {
                reidDevice = r.GetProperty("device").GetString();
                reidPrec = r.GetProperty("model").GetString();
            }
        }

        var models = o.Get("models", Path.Combine(repo, "models"));
        var outDir = o.Get("out", Path.Combine(Path.GetTempPath(), "apg-vision", Path.GetFileNameWithoutExtension(source)));
        Directory.CreateDirectory(outDir);
        int? maxW = o.Has("max-width") ? (int)o.Get("max-width", 0.0) : null;
        int? threads = o.Has("threads") ? (int)o.Get("threads", 0.0) : null;
        var precision = o.Get("precision");
        var live = source.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase);

        var layout = VisionLayout.Load(layoutPath);
        var mask = new Imaging.PrivacyMask(layout.PrivacyMasks ?? []);
        using var det = YoloxDetector.Open(Path.Combine(models, o.Get("detector", "yolox-tiny-coco"), $"{o.Get("detector-version", "0.1.0")}-{prec}"), device, device is "CPU" ? threads : null, precision);
        using var reid = noReid ? null : OsnetEmbedder.Open(Path.Combine(models, "osnet-x0_25-msmt17", $"0.1.0-{reidPrec ?? prec}"), reidDevice ?? device,
            (reidDevice ?? device) is "CPU" ? threads : null, precision);
        var origin = live ? DateTimeOffset.Now : new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7));
        var pipe = new VisionPipeline(layout, fps, reid, origin) { IncludeCars = o.Has("cars"), SizeFilter = !o.Has("no-size-filter") };
        Console.WriteLine($"apg-vision: {source} @ {fps} fps, {det.Description}{(reid is null ? "" : ", ReID " + reid.Description)}");
        if (layout.ReprojErrorM is { } err)
        {
            Console.WriteLine($"hiệu chỉnh: sai số chiếu ngược {err * 100:0.0} cm");
        }

        using var src = new FfmpegFrameSource(source, fps, maxW,
            o.Has("start") ? TimeSpan.FromSeconds(o.Get("start", 0.0)) : null,
            o.Has("duration") ? TimeSpan.FromSeconds(o.Get("duration", 0.0)) : null);
        using var events = new StreamWriter(Path.Combine(outDir, "events.jsonl"));
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        var detMs = new List<double>();
        var totalMs = new List<double>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        double lastT = 0;
        var frames = 0;
        var sw = Stopwatch.StartNew();
        var wall = Stopwatch.StartNew();
        foreach (var f in src.Frames(cts.Token))
        {
            var t = live ? wall.Elapsed.TotalSeconds : f.Pts.TotalSeconds;
            mask.Apply(f.Image);
            sw.Restart();
            var dets = det.Detect(f.Image, YoloxDetector.PipelineClasses);
            detMs.Add(sw.Elapsed.TotalMilliseconds);
            var evs = pipe.OnFrame(t, f.Image, dets);
            totalMs.Add(sw.Elapsed.TotalMilliseconds);
            Emit(evs, events, counts, outDir, f, src);
            lastT = t;
            frames++;
            if (o.Has("verbose") && frames % (int)Math.Max(1, fps * 5) == 0)
            {
                Console.WriteLine($"  {t,7:0.0}s  {dets.Count} det, xe {dets.Count(d => d.ClassId is 1 or 3)}, người {dets.Count(d => d.ClassId == 0)}");
            }
        }

        Emit(pipe.Drain(lastT + 1, 90), events, counts, outDir, null, src);
        File.WriteAllLines(Path.Combine(outDir, "replay.jsonl"), [ReplayHeader(layoutPath, fps), .. pipe.ReplayLines]);

        var summary = new
        {
            source,
            frames,
            seconds = Math.Round(lastT, 1),
            fps,
            frame_size = $"{src.Width}x{src.Height}",
            model = det.Description,
            machine = $"{Environment.OSVersion} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} luồng",
            detector_ms = Stats(detMs),
            frame_ms = Stats(totalMs),
            vehicle_tracks = pipe.VehicleTracksSeen,
            person_tracks = pipe.PersonTracksSeen,
            size_rejected = pipe.SizeRejected,
            events = counts,
        };
        var text = JsonSerializer.Serialize(summary, Pretty);
        File.WriteAllText(Path.Combine(outDir, "summary.json"), text);
        Console.WriteLine(text);
        Console.WriteLine($"Ghi ở {outDir}");
        return 0;
    }

    private static void Emit(IReadOnlyList<VisionEvent> evs, StreamWriter w, Dictionary<string, int> counts, string outDir, Frame? f, FfmpegFrameSource src)
    {
        foreach (var e in evs)
        {
            counts[e.Type] = counts.GetValueOrDefault(e.Type) + 1;
            Console.WriteLine($"{e.At,7:0.0}s  {e.Text}");
            string? snap = null;
            if (e.Type is "alert" && f is not null)
            {
                snap = Path.Combine(outDir, string.Create(CultureInfo.InvariantCulture, $"alert-{e.At:0000.0}s.jpg"));
                Snapshot.SaveJpeg(f.Image, snap);
            }

            w.WriteLine(JsonSerializer.Serialize(new { at = Math.Round(e.At, 2), type = e.Type, text = e.Text, snapshot = snap, data = e.Data }));
        }

        w.Flush();
        _ = src;
    }

    /// <summary>Dòng layout cho tools/Replay: chép slots/exits/door_lines/door_rules từ layout gốc, bỏ phần hiệu chỉnh.</summary>
    private static string ReplayHeader(string layoutPath, double fps)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(layoutPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!.AsObject();
        node.Remove("calibration");
        node.Remove("homography");
        node["type"] = "layout";
        node["fps"] = fps;
        var ordered = new System.Text.Json.Nodes.JsonObject { ["type"] = "layout" };
        foreach (var kv in node.ToList())
        {
            if (kv.Key is not "type")
            {
                node.Remove(kv.Key);
                ordered[kv.Key] = kv.Value;
            }
        }

        return ordered.ToJsonString();
    }

    private static object Stats(List<double> v)
    {
        if (v.Count == 0)
        {
            return new { };
        }

        var s = v.Order().ToList();
        double P(double q) => s[(int)Math.Min(s.Count - 1, Math.Round(q * (s.Count - 1)))];
        return new { p50 = Math.Round(P(0.5), 1), p95 = Math.Round(P(0.95), 1), max = Math.Round(s[^1], 1), n = s.Count };
    }
}

/// <summary>Ghi khung BGR ra JPEG qua ffmpeg (ảnh lúc cảnh báo).</summary>
internal static class Snapshot
{
    public static void SaveJpeg(Imaging.BgrImage img, string path)
    {
        var psi = new ProcessStartInfo(FfmpegFrameSource.Tool("ffmpeg")) { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "bgr24", "-s", $"{img.Width}x{img.Height}", "-i", "pipe:0", "-frames:v", "1", "-q:v", "3", path })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        p.StandardInput.BaseStream.Write(img.Data, 0, img.Width * img.Height * 3);
        p.StandardInput.Close();
        p.WaitForExit();
    }
}

/// <summary><c>apg-vision bench</c>: đo độ trễ detector + ReID trên khung thật. Trên Mac chỉ để so tương đối, không đại diện máy ở quán.</summary>
internal static class Bench
{
    public static int Run(Cli o, string repo)
    {
        var source = o.Get("source") ?? throw new ArgumentException("Thiếu --source", nameof(o));
        var n = (int)o.Get("frames", 100.0);
        var models = o.Get("models", Path.Combine(repo, "models"));
        int? threads = o.Has("threads") ? (int)o.Get("threads", 0.0) : null;
        foreach (var prec in new[] { "fp32", "int8" })
        {
            using var det = YoloxDetector.Open(Path.Combine(models, o.Get("detector", "yolox-tiny-coco"), $"{o.Get("detector-version", "0.1.0")}-{prec}"), o.Get("device", "CPU"), threads, o.Get("precision"));
            using var src = new FfmpegFrameSource(source, o.Get("fps", 6.0), o.Has("max-width") ? (int)o.Get("max-width", 0.0) : null);
            var ms = new List<double>();
            var sw = new Stopwatch();
            foreach (var f in src.Frames().Take(n + 5))
            {
                sw.Restart();
                det.Detect(f.Image);
                if (f.Index >= 5)
                {
                    ms.Add(sw.Elapsed.TotalMilliseconds); // bỏ 5 khung khởi động
                }
            }

            ms.Sort();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{prec}: {det.Description}, {src.Width}x{src.Height}, n={ms.Count}, p50={ms[ms.Count / 2]:0.0} ms, p95={ms[(int)(ms.Count * 0.95)]:0.0} ms (letterbox + infer + NMS)"));
        }

        Console.WriteLine($"Máy: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} luồng. Không đại diện PC ở quán.");
        return 0;
    }
}
