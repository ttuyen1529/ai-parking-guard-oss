using System.Globalization;

namespace Apg.Vision.Inference;

/// <summary>Một tổ hợp thiết bị và mô hình để thử lúc cài (TUY-117). <c>Hint</c> là INFERENCE_PRECISION_HINT, null = mặc định của thiết bị.</summary>
public sealed record Candidate(string Device, string Model, string? Hint = null)
{
    public string Label => $"{Device} {Model}{(Hint is null ? "" : "/" + Hint)}";

    /// <summary>Thứ tự thử: CPU INT8, CPU FP32, iGPU (FP32 IR chạy f16 mặc định), iGPU INT8, NPU FP32. NPU INT8 bỏ vì lệch điểm tới 0,19 (FINDINGS 23/11/2026).</summary>
    public static IReadOnlyList<Candidate> For(IEnumerable<string> devices)
    {
        var list = new List<Candidate> { new("CPU", "int8"), new("CPU", "fp32") };
        var devs = devices.ToList();
        if (devs.Exists(d => d.StartsWith("GPU", StringComparison.Ordinal)))
        {
            list.Add(new("GPU", "fp32"));
            list.Add(new("GPU", "int8"));
        }

        if (devs.Contains("NPU"))
        {
            list.Add(new("NPU", "fp32"));
        }

        return list;
    }
}

/// <summary>
/// Kết quả đo một tổ hợp. <c>DetP50Ms/DetP95Ms</c>: cả khung (letterbox từ ảnh gốc + suy luận + NMS), là số dùng để chọn.
/// <c>InferP50Ms</c>: chỉ suy luận trên ảnh đã letterbox (+ NMS), để so với đo thủ công bằng research/bench.
/// <c>DetF1</c>: độ khớp detection với mốc CPU FP32/f32 (cùng lớp, IoU ≥ 0,8, lệch điểm ≤ 0,05).
/// </summary>
public sealed record Measurement(Candidate Candidate, double DetP50Ms, double DetP95Ms, double DetF1, double? ReidP50Ms, double? ReidCosineMin, string? Error = null, double? InferP50Ms = null)
{
    public bool Ran => Error is null;
}

/// <summary>Tham số chọn cấu hình. Mặc định theo docs/tech/03: ≤ 120 ms mỗi khung ở 6 fps, apg-edge ≤ 35% CPU.</summary>
public sealed record SelectOptions
{
    public int Cameras { get; init; } = 1;

    public IReadOnlyList<double> FpsSteps { get; init; } = [6, 5, 4, 3];

    public double MinDetF1 { get; init; } = 0.9;

    public double MinReidCosine { get; init; } = 0.97;

    /// <summary>Số crop người cần ReID trung bình mỗi khung (chỉ lúc mở vé và lúc dắt xe ra, nên thấp).</summary>
    public double ReidPerFrame { get; init; } = 0.5;

    /// <summary>Phần thời gian mỗi giây được dùng cho suy luận: CPU chia với phần mềm bán hàng và giải mã, iGPU/NPU thì rảnh hơn.</summary>
    public double CpuBudget { get; init; } = 0.35;

    public double AcceleratorBudget { get; init; } = 0.7;

    public double MaxFrameMs { get; init; } = 120;
}

/// <summary>Cấu hình chọn được. <c>Mode</c>: "vision" hoặc "events_only" (không tổ hợp nào đủ nhanh và đúng: chỉ dùng sự kiện đầu ghi).</summary>
public sealed record VisionConfig(string Mode, Candidate? Detector, Candidate? Reid, double Fps, int MaxCameras, bool ReidEnabled, IReadOnlyList<string> Notes);

/// <summary>Logic chọn thuần (có test), tách khỏi phần đo.</summary>
public static class ConfigSelector
{
    public static VisionConfig Select(IReadOnlyList<Measurement> ms, SelectOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(ms);
        var o = options ?? new SelectOptions();
        var notes = new List<string>();
        foreach (var m in ms)
        {
            if (!m.Ran)
            {
                notes.Add($"{m.Candidate.Label}: lỗi, bỏ ({m.Error})");
            }
            else if (m.DetF1 < o.MinDetF1)
            {
                notes.Add(Inv($"{m.Candidate.Label}: detection khớp mốc {m.DetF1:0.00} < {o.MinDetF1}, bỏ dù p95 {m.DetP95Ms:0.0} ms"));
            }
        }

        var detOk = ms.Where(m => m.Ran && m.DetF1 >= o.MinDetF1).ToList();
        var reidOk = ms.Where(m => m.Ran && m.ReidP50Ms is not null && m.ReidCosineMin >= o.MinReidCosine).ToList();
        foreach (var m in ms.Where(m => m.Ran && m.ReidCosineMin is { } c && c < o.MinReidCosine))
        {
            notes.Add(Inv($"{m.Candidate.Label}: ReID cosine {m.ReidCosineMin:0.000} < {o.MinReidCosine}, không dùng cho ReID"));
        }

        // Với mỗi fps từ cao xuống: chọn tổ hợp detector (và ReID nếu được) cho nhiều camera nhất, hòa thì p95 thấp hơn.
        foreach (var withReid in new[] { true, false })
        {
            if (withReid && reidOk.Count == 0)
            {
                notes.Add("Không có tổ hợp ReID đạt, thử không ReID");
                continue;
            }

            foreach (var fps in o.FpsSteps)
            {
                var best = detOk
                    .Select(d =>
                    {
                        var r = withReid ? BestReid(reidOk, d) : null;
                        return (Det: d, Reid: r, Cams: Cameras(d, r, fps, o));
                    })
                    .Where(x => x.Cams >= o.Cameras && x.Det.DetP95Ms <= o.MaxFrameMs)
                    .OrderByDescending(x => x.Cams)
                    .ThenBy(x => x.Det.DetP95Ms)
                    .FirstOrDefault();
                if (best.Det is not null)
                {
                    if (!withReid)
                    {
                        notes.Add("Tắt ReID để đủ ngân sách");
                    }

                    return new VisionConfig("vision", best.Det.Candidate, best.Reid?.Candidate, fps, best.Cams, withReid, notes);
                }
            }
        }

        notes.Add(Inv($"Không tổ hợp nào chạy được {o.Cameras} camera ở {o.FpsSteps[^1]} fps: chỉ dùng sự kiện đầu ghi"));
        return new VisionConfig("events_only", null, null, 0, 0, false, notes);
    }

    /// <summary>Số camera tối đa: mỗi thiết bị một ngân sách riêng; detector và ReID cùng thiết bị thì cộng dồn.</summary>
    public static int Cameras(Measurement det, Measurement? reid, double fps, SelectOptions o)
    {
        ArgumentNullException.ThrowIfNull(det);
        ArgumentNullException.ThrowIfNull(o);
        var load = new Dictionary<string, double>(StringComparer.Ordinal) { [det.Candidate.Device] = fps * det.DetP95Ms };
        if (reid?.ReidP50Ms is { } r)
        {
            load[reid.Candidate.Device] = load.GetValueOrDefault(reid.Candidate.Device) + (fps * o.ReidPerFrame * r);
        }

        var cams = int.MaxValue;
        foreach (var (dev, msPerSecond) in load)
        {
            var budget = 1000 * (dev is "CPU" ? o.CpuBudget : o.AcceleratorBudget);
            cams = Math.Min(cams, msPerSecond <= 0 ? 64 : (int)Math.Floor(budget / msPerSecond));
        }

        return Math.Min(cams, 64);
    }

    private static Measurement? BestReid(List<Measurement> reidOk, Measurement det)
    {
        // Ưu tiên ReID khác thiết bị với detector (chia tải), rồi nhanh nhất.
        return reidOk.OrderBy(r => string.Equals(r.Candidate.Device, det.Candidate.Device, StringComparison.Ordinal) ? 1 : 0).ThenBy(r => r.ReidP50Ms).FirstOrDefault();
    }

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
