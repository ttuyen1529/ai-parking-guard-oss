using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Apg.Vision.Detection;
using Apg.Vision.Imaging;
using Apg.Vision.Reid;
using Apg.Vision.Video;

namespace Apg.Vision.Inference;

/// <summary>
/// <c>apg-vision autoconfig</c> (TUY-117): đo mọi tổ hợp thiết bị/mô hình có trên máy, kiểm độ khớp detection và ReID với mốc
/// CPU FP32/f32 trên cùng ảnh, rồi chọn thiết bị, fps, số camera, ReID hoặc chế độ chỉ sự kiện. Đo được dưới tải giả
/// (<c>--load-threads</c>, mô phỏng phần mềm bán hàng chiếm CPU). Ghi <c>vision-config.json</c>.
/// </summary>
internal static class AutoConfigRunner
{
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static int Run(Cli o, string repo)
    {
        var models = o.Get("models", Path.Combine(repo, "models"));
        var imagesDir = o.Get("images", Path.Combine(repo, "research", "reference", "images"));
        var iters = (int)o.Get("iters", 60.0);
        var loadThreads = (int)o.Get("load-threads", 0.0);
        var loadDuty = o.Get("load-duty", 0.8);
        var options = new SelectOptions { Cameras = (int)o.Get("cameras", 1.0) };
        var outPath = o.Get("out", Path.Combine(repo, "vision-config.json"));

        var images = Directory.EnumerateFiles(imagesDir).Where(p => p.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).Select(FfmpegFrameSource.ReadImage).ToList();
        if (images.Count == 0)
        {
            throw new InvalidOperationException($"Không có ảnh .jpg/.png ở {imagesDir}");
        }

        var devices = OpenVinoNativeBackend.AvailableDevices();
        Console.WriteLine($"OpenVINO {OpenVinoNativeBackend.Version()}, thiết bị: {string.Join(", ", devices)}; {images.Count} ảnh, {iters} lần đo mỗi tổ hợp, tải giả {loadThreads} luồng × {loadDuty:P0}");

        // Mốc: CPU FP32 ép f32, giống mốc ORT CPU EP trong research/reference (verify-reference).
        List<IReadOnlyList<Det>> baseDets;
        List<BgrImage> crops;
        List<float[]> baseEmb;
        using (var det = YoloxDetector.Open(Dir(models, "yolox", "fp32"), "CPU", null, "f32"))
        using (var reid = OsnetEmbedder.Open(Dir(models, "osnet", "fp32"), "CPU", null, "f32"))
        {
            baseDets = [.. images.Select(i => det.Detect(i, YoloxDetector.PipelineClasses))];
            crops = [.. images.Zip(baseDets).SelectMany(p => p.Second.Where(d => d.ClassId == 0).Take(3).Select(d => CropOf(p.First, d))).OfType<BgrImage>()];
            baseEmb = [.. crops.Select(reid.Embed)];
        }

        Console.WriteLine($"Mốc CPU fp32/f32: {baseDets.Sum(d => d.Count)} detection, {crops.Count} crop người");

        using var load = loadThreads > 0 ? new CpuLoad(loadThreads, loadDuty) : null;
        var results = new List<Measurement>();
        foreach (var c in Candidate.For(devices))
        {
            var m = Measure(c, models, images, baseDets, crops, baseEmb, iters);
            results.Add(m);
            Console.WriteLine(m.Ran
                ? Inv($"{c.Label,-14} khung p50 {m.DetP50Ms,6:0.0} p95 {m.DetP95Ms,6:0.0} ms (suy luận {m.InferP50Ms,5:0.0})  khớp {m.DetF1:0.00}  ReID p50 {m.ReidP50Ms,5:0.0} ms cos≥{m.ReidCosineMin:0.000}")
                : $"{c.Label,-14} LỖI: {m.Error}");
        }

        var cfg = ConfigSelector.Select(results, options);
        Console.WriteLine(cfg.Mode is "vision"
            ? Inv($"Chọn: detector {cfg.Detector!.Label}, ReID {(cfg.ReidEnabled ? cfg.Reid!.Label : "tắt")}, {cfg.Fps} fps, tối đa {cfg.MaxCameras} camera")
            : "Chọn: chỉ dùng sự kiện đầu ghi");
        cfg.Notes.ToList().ForEach(n => Console.WriteLine("  - " + n));

        var doc = new
        {
            generated_at = DateTimeOffset.Now,
            machine = new
            {
                os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                logical_cpus = Environment.ProcessorCount,
                openvino = OpenVinoNativeBackend.Version(),
                devices,
            },
            conditions = new { images = images.Count, iters, load_threads = loadThreads, load_duty = loadDuty },
            options,
            config = cfg,
            measurements = results,
        };
        File.WriteAllText(outPath, JsonSerializer.Serialize(doc, Pretty));
        Console.WriteLine($"Ghi {outPath}");
        return 0;
    }

    private static Measurement Measure(Candidate c, string models, List<BgrImage> images, List<IReadOnlyList<Det>> baseDets, List<BgrImage> crops, List<float[]> baseEmb, int iters)
    {
        try
        {
            using var det = YoloxDetector.Open(Dir(models, "yolox", c.Model), c.Device, null, c.Hint);
            var ms = new List<double>();
            var sw = new Stopwatch();
            int tp = 0, nGot = 0, nRef = 0;
            for (var k = 0; k < iters + 5; k++)
            {
                var i = k % images.Count;
                sw.Restart();
                var got = det.Detect(images[i], YoloxDetector.PipelineClasses);
                if (k >= 5)
                {
                    ms.Add(sw.Elapsed.TotalMilliseconds); // bỏ 5 lần khởi động
                }

                if (k < images.Count)
                {
                    tp += Matched(baseDets[i], got);
                    nGot += got.Count;
                    nRef += baseDets[i].Count;
                }
            }

            var f1 = nGot + nRef == 0 ? 1 : 2.0 * tp / (nGot + nRef);

            // Chỉ suy luận (ảnh đã letterbox sẵn), để đối chiếu research/bench/latency.py.
            var lbs = images.Select(img =>
            {
                var lb = new BgrImage(ImageOps.YoloxSize, ImageOps.YoloxSize);
                return (Img: lb, Info: ImageOps.Letterbox(img, lb));
            }).ToList();
            var ims = new List<double>();
            for (var k = 0; k < iters + 5; k++)
            {
                var (lb, info) = lbs[k % lbs.Count];
                sw.Restart();
                det.RunLetterboxed(lb, info, YoloxDetector.PipelineClasses);
                if (k >= 5)
                {
                    ims.Add(sw.Elapsed.TotalMilliseconds);
                }
            }

            double? reidP50 = null, cosMin = null;
            if (crops.Count > 0)
            {
                using var reid = OsnetEmbedder.Open(Dir(models, "osnet", c.Model), c.Device, null, c.Hint);
                var rms = new List<double>();
                cosMin = 1.0;
                for (var k = 0; k < Math.Max(iters, crops.Count) + 5; k++)
                {
                    var i = k % crops.Count;
                    sw.Restart();
                    var e = reid.Embed(crops[i]);
                    if (k >= 5)
                    {
                        rms.Add(sw.Elapsed.TotalMilliseconds);
                    }

                    if (k < crops.Count)
                    {
                        cosMin = Math.Min(cosMin.Value, OsnetEmbedder.Cosine(e, baseEmb[i]));
                    }
                }

                reidP50 = Pct(rms, 0.5);
            }

            return new Measurement(c, Pct(ms, 0.5), Pct(ms, 0.95), Math.Round(f1, 3), reidP50, cosMin is null ? null : Math.Round(cosMin.Value, 4), InferP50Ms: Pct(ims, 0.5));
        }
        catch (Exception e) when (e is Native.OpenVinoException or InvalidOperationException or InvalidDataException or FileNotFoundException or DirectoryNotFoundException)
        {
            return new Measurement(c, 0, 0, 0, null, null, e.Message.Split('\n')[0]);
        }
    }

    /// <summary>Số detection khớp mốc: cùng lớp, IoU ≥ 0,8, lệch điểm ≤ 0,05, mỗi detection mốc dùng một lần.</summary>
    internal static int Matched(IReadOnlyList<Det> reference, IReadOnlyList<Det> got)
    {
        var used = new bool[got.Count];
        var n = 0;
        foreach (var r in reference)
        {
            var best = -1;
            var bestIou = 0.8;
            for (var j = 0; j < got.Count; j++)
            {
                if (!used[j] && got[j].ClassId == r.ClassId && Math.Abs(got[j].Score - r.Score) <= 0.05 && r.Iou(got[j]) is var iou && iou >= bestIou)
                {
                    best = j;
                    bestIou = iou;
                }
            }

            if (best >= 0)
            {
                used[best] = true;
                n++;
            }
        }

        return n;
    }

    private static BgrImage? CropOf(BgrImage img, Det d)
    {
        int x1 = (int)Math.Max(0, d.X1), y1 = (int)Math.Max(0, d.Y1), x2 = (int)Math.Min(img.Width, d.X2), y2 = (int)Math.Min(img.Height, d.Y2);
        return x2 - x1 >= 16 && y2 - y1 >= 32 ? img.Crop(x1, y1, x2, y2) : null;
    }

    private static string Dir(string models, string kind, string model) =>
        Path.Combine(models, kind is "yolox" ? "yolox-tiny-coco" : "osnet-x0_25-msmt17", $"0.1.0-{model}");

    private static double Pct(List<double> v, double q)
    {
        var s = v.Order().ToList();
        return Math.Round(s[(int)Math.Min(s.Count - 1, Math.Round(q * (s.Count - 1)))], 2);
    }

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>Tải CPU giả: mỗi luồng quay vòng <c>duty</c> của mỗi 10 ms, mô phỏng phần mềm bán hàng chạy song song.</summary>
    private sealed class CpuLoad : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Thread[] _threads;

        public CpuLoad(int threads, double duty)
        {
            _threads = [.. Enumerable.Range(0, threads).Select(_ => new Thread(() => Spin(duty, _cts.Token)) { IsBackground = true })];
            Array.ForEach(_threads, t => t.Start());
        }

        public void Dispose()
        {
            _cts.Cancel();
            Array.ForEach(_threads, t => t.Join());
            _cts.Dispose();
        }

        private static void Spin(double duty, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            double x = 1;
            while (!ct.IsCancellationRequested)
            {
                var start = sw.Elapsed.TotalMilliseconds;
                while (sw.Elapsed.TotalMilliseconds - start < 10 * duty)
                {
                    x = Math.Sqrt(x + 1.000001);
                }

                Thread.Sleep(TimeSpan.FromMilliseconds(10 * (1 - duty)));
            }

            GC.KeepAlive(x);
        }
    }
}
