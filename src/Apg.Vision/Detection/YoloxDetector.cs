using Apg.Vision.Imaging;
using Apg.Vision.Inference;

namespace Apg.Vision.Detection;

/// <summary>Một detection trên ảnh gốc (pixel), lớp COCO.</summary>
public sealed record Det(int ClassId, double Score, double X1, double Y1, double X2, double Y2, int Row)
{
    public double Iou(Det o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var ix = Math.Max(0, Math.Min(X2, o.X2) - Math.Max(X1, o.X1));
        var iy = Math.Max(0, Math.Min(Y2, o.Y2) - Math.Max(Y1, o.Y1));
        var inter = ix * iy;
        var u = ((X2 - X1) * (Y2 - Y1)) + ((o.X2 - o.X1) * (o.Y2 - o.Y1)) - inter;
        return u > 0 ? inter / u : 0;
    }
}

/// <summary>
/// YOLOX-Tiny 416 (research/README.md "Hợp đồng đầu vào, đầu ra"): letterbox → tensor BGR 0..255 → [1,3549,85]
/// đã decode/sigmoid → score = obj·max(cls) ≥ 0,3 → NMS theo lớp 0,45 → chia bbox cho r.
/// </summary>
public sealed class YoloxDetector : IDisposable
{
    public const int Rows = 3549;
    public const int Cols = 85;

    /// <summary>Lớp COCO pipeline cần: person 0, bicycle 1, car 2, motorcycle 3 (PIPELINE_CLASS_MAP).</summary>
    public static readonly IReadOnlySet<int> PipelineClasses = new HashSet<int> { 0, 1, 2, 3 };

    private readonly IInferenceBackend _backend;
    private readonly BgrImage _lb = new(ImageOps.YoloxSize, ImageOps.YoloxSize);
    private readonly float[] _input = new float[3 * ImageOps.YoloxSize * ImageOps.YoloxSize];
    private readonly float[] _output = new float[Rows * Cols];

    public YoloxDetector(IInferenceBackend backend) => _backend = backend;

    public static YoloxDetector Open(string modelDir, string device = "CPU", int? threads = null, string? precision = null)
    {
        var pkg = ModelPackage.Open(modelDir);
        return new YoloxDetector(new OpenVinoNativeBackend(pkg.ModelXml, [1, 3, ImageOps.YoloxSize, ImageOps.YoloxSize], device, threads, precision));
    }

    public string Description => _backend.Description;

    public double ConfThreshold { get; init; } = 0.3;

    public double NmsIou { get; init; } = 0.45;

    /// <summary>Đầu ra thô của lần chạy gần nhất ([3549×85]).</summary>
    public ReadOnlySpan<float> LastRaw => _output;

    public LetterboxInfo LastLetterbox { get; private set; }

    public IReadOnlyList<Det> Detect(BgrImage frame, IReadOnlySet<int>? classes = null)
    {
        LastLetterbox = ImageOps.Letterbox(frame, _lb);
        return RunLetterboxed(_lb, LastLetterbox, classes);
    }

    /// <summary>Chạy trên ảnh đã letterbox sẵn (để đối chiếu với research/reference/out/*.letterbox.png).</summary>
    public IReadOnlyList<Det> RunLetterboxed(BgrImage lb416, LetterboxInfo lb, IReadOnlySet<int>? classes = null)
    {
        ImageOps.ToChwBgr(lb416, _input);
        _backend.Infer(_input, _output);
        return Postprocess(_output, lb.Ratio, ConfThreshold, NmsIou, classes);
    }

    public static IReadOnlyList<Det> Postprocess(ReadOnlySpan<float> raw, double ratio, double conf, double nmsIou, IReadOnlySet<int>? classes = null)
    {
        var cands = new List<Det>();
        for (var i = 0; i < Rows; i++)
        {
            var row = raw.Slice(i * Cols, Cols);
            var best = 0;
            var bestV = row[5];
            for (var c = 1; c < 80; c++)
            {
                if (row[5 + c] > bestV)
                {
                    bestV = row[5 + c];
                    best = c;
                }
            }

            var score = row[4] * bestV;
            if (score < conf || (classes is not null && !classes.Contains(best)))
            {
                continue;
            }

            double cx = row[0], cy = row[1], w = row[2], h = row[3];
            cands.Add(new Det(best, score, (cx - (w / 2)) / ratio, (cy - (h / 2)) / ratio, (cx + (w / 2)) / ratio, (cy + (h / 2)) / ratio, i));
        }

        // NMS theo lớp, tham lam theo điểm giảm dần như cv2.dnn.NMSBoxes (bỏ khi IoU > ngưỡng).
        var kept = new List<Det>();
        foreach (var g in cands.GroupBy(d => d.ClassId))
        {
            var sorted = g.OrderByDescending(d => d.Score).ToList();
            var keep = new List<Det>();
            foreach (var d in sorted)
            {
                if (keep.TrueForAll(k => k.Iou(d) <= nmsIou))
                {
                    keep.Add(d);
                }
            }

            kept.AddRange(keep);
        }

        return [.. kept.OrderByDescending(d => d.Score)];
    }

    public void Dispose() => _backend.Dispose();
}
