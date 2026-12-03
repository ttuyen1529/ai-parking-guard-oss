using System.Globalization;
using System.Text;
using System.Text.Json;
using Apg.Vision.Detection;
using Apg.Vision.Imaging;
using Apg.Vision.Inference;
using Apg.Vision.Reid;
using Apg.Vision.Video;

namespace Apg.Vision.Reference;

/// <summary>Kết quả đối chiếu một mục (một precision, một bước).</summary>
public sealed record CheckLine(string Image, string Step, string Precision, bool Ok, string Detail);

/// <summary>
/// Đối chiếu runtime C# với đầu ra tham chiếu của research (research/reference/README.md, 4 bước): letterbox, YOLOX thô,
/// detection sau NMS, embedding OSNet. Chuẩn là ORT CPU EP trên <c>model.onnx</c>; C# chạy IR qua API C OpenVINO.
/// Thư mục tham chiếu phải sinh từ đúng mô hình đang có (SHA-256 <c>model.onnx</c> ở manifest), nếu không bỏ qua precision đó.
/// </summary>
public static class ReferenceCheck
{
#pragma warning disable MA0051 // giữ 4 bước theo thứ tự của research/reference/README.md
    public static IReadOnlyList<CheckLine> Run(string referenceDir, string modelsRoot, string imagesDir, string device = "CPU", TextWriter? log = null)
    {
        var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(referenceDir, "manifest.json"))).RootElement;
        var tol = manifest.GetProperty("suggested_tolerance");
        var lines = new List<CheckLine>();
        var precisions = new[] { "fp32", "int8" };
        var dets = new Dictionary<string, YoloxDetector>(StringComparer.Ordinal);
        var embs = new Dictionary<string, OsnetEmbedder>(StringComparer.Ordinal);
        try
        {
            foreach (var p in precisions)
            {
                var y = Model(manifest, $"yolox-{p}", modelsRoot, lines);
                if (y is not null)
                {
                    dets[p] = YoloxDetector.Open(y, device, precision: "f32");
                }

                var o = Model(manifest, $"osnet-{p}", modelsRoot, lines);
                if (o is not null)
                {
                    embs[p] = OsnetEmbedder.Open(o, device, precision: "f32");
                }
            }

            foreach (var img in manifest.GetProperty("images").EnumerateArray())
            {
                var file = img.GetProperty("image").GetString()!;
                var stem = Path.GetFileNameWithoutExtension(file);
                var src = FfmpegFrameSource.ReadImage(Path.Combine(imagesDir, Path.GetFileName(file)));
                var refLb = FfmpegFrameSource.ReadImage(Path.Combine(referenceDir, "out", $"{stem}.letterbox.png"));

                // 1. Letterbox. JPEG giải mã bằng FFmpeg khác libjpeg của cv2 vài mức xám, nên ở đây chỉ báo độ lệch;
                //    tiêu chí đạt là ≥ 99% điểm ảnh lệch ≤ 2 và tỉ lệ r khớp.
                var lb = new BgrImage(ImageOps.YoloxSize, ImageOps.YoloxSize);
                var info = ImageOps.Letterbox(src, lb);
                var r = img.GetProperty("letterbox").GetProperty("ratio").GetDouble();
                var (maxD, frac1, frac2) = Diff(lb.Data, refLb.Data);
                lines.Add(new CheckLine(stem, "letterbox", "-", Math.Abs(info.Ratio - r) < 1e-12 && frac2 <= 0.01,
                    string.Create(CultureInfo.InvariantCulture, $"r={info.Ratio:0.######} max|Δ|={maxD} lệch>1: {frac1:P2} lệch>2: {frac2:P2}")));

                foreach (var (p, det) in dets)
                {
                    // 2. Đầu ra thô, đầu vào là đúng letterbox.png của research.
                    var got = det.RunLetterboxed(refLb, new LetterboxInfo(r, info.NewW, info.NewH));
                    var npz = Npz.Read(Path.Combine(referenceDir, "out", $"{stem}.yolox.{p}.npz"));
                    var rows = npz["rows"].I32!;
                    var vals = npz["values"].F32!;
                    var (maxAll, maxBox, maxProb) = RawDiff(det.LastRaw, rows, vals);
                    // OpenVINO CPU lệch ORT CPU EP (mốc) ở cả x86 lẫn ARM, Python OpenVINO cho đúng cùng số với binding này
                    // (đo 23/11/2026, Core Ultra 5 và Apple M). Nên so điểm obj/lớp mọi hàng và bbox của hàng score > 0,1,
                    // không so |Δ| tất cả (cột bbox của hàng điểm thấp lệch tới ~1,5 px mà không ảnh hưởng detection).
                    var pTol = TolOr(tol, $"yolox_{p}_raw_prob", p is "fp32" ? 0.02 : 0.15);
                    var bTol = TolOr(tol, $"yolox_{p}_raw_box_px", p is "fp32" ? 1.0 : 7.0);
                    var rawOk = maxProb <= pTol && maxBox <= bTol;
                    var rule = string.Create(CultureInfo.InvariantCulture, $"dung sai điểm ≤ {pTol}, bbox(score>0,1) ≤ {bTol} px");

                    lines.Add(new CheckLine(stem, "yolox_raw", p, rawOk,
                        string.Create(CultureInfo.InvariantCulture, $"max|Δ| tất cả={maxAll:0.000}, điểm={maxProb:0.0000}, bbox(score>0,1)={maxBox:0.000} px ({rule})")));

                    // 3. Detection sau NMS so với ort_cpu.
                    var refDets = JsonDocument.Parse(File.ReadAllText(Path.Combine(referenceDir, "out", $"{stem}.dets.json"))).RootElement.GetProperty(p).GetProperty("ort_cpu");
                    var scoreTol = p is "fp32" ? 0.02 : 0.05;
                    int matched = 0, total = 0;
                    double dScore = 0;
                    foreach (var d in refDets.EnumerateArray())
                    {
                        total++;
                        var rd = new Det(d.GetProperty("class_id").GetInt32(), d.GetProperty("score").GetDouble(), d.GetProperty("x1").GetDouble(), d.GetProperty("y1").GetDouble(), d.GetProperty("x2").GetDouble(), d.GetProperty("y2").GetDouble(), 0);
                        var best = got.Where(g => g.ClassId == rd.ClassId).Select(g => (Iou: g.Iou(rd), g)).OrderByDescending(t => t.Iou).FirstOrDefault();
                        if (best.g is not null && best.Iou >= 0.9 && Math.Abs(best.g.Score - rd.Score) <= scoreTol)
                        {
                            matched++;
                            dScore = Math.Max(dScore, Math.Abs(best.g.Score - rd.Score));
                        }
                    }

                    // INT8: OpenVINO chạy kernel INT8 riêng, ORT chạy QDQ; detection sát ngưỡng 0,3 có thể vào/ra. Cho lệch 1.
                    var detsOk = p is "fp32" ? matched == total && got.Count == total : matched >= total - 1 && Math.Abs(got.Count - total) <= 1;
                    lines.Add(new CheckLine(stem, "dets", p, detsOk,
                        string.Create(CultureInfo.InvariantCulture, $"khớp {matched}/{total}, C# có {got.Count}, max|Δscore|={dScore:0.0000}")));
                }

                // 4. OSNet trên crop đã resize sẵn.
                var crops = img.TryGetProperty("crops", out var cr) ? cr.GetArrayLength() : 0;
                if (crops > 0 && embs.Count > 0)
                {
                    var npz = Npz.Read(Path.Combine(referenceDir, "out", $"{stem}.osnet.npz"));
                    foreach (var (p, emb) in embs)
                    {
                        var refE = npz[$"emb_{p}"].F32!;
                        var minCos = 1.0;
                        for (var k = 0; k < crops; k++)
                        {
                            var crop = FfmpegFrameSource.ReadImage(Path.Combine(referenceDir, "out", $"{stem}.crop{k}.png"));
                            var e = emb.Embed(crop);
                            minCos = Math.Min(minCos, OsnetEmbedder.Cosine(e, refE.AsSpan(k * OsnetEmbedder.Dim, OsnetEmbedder.Dim)));
                        }

                        var thr = tol.GetProperty("osnet_cosine_same_precision").GetDouble();
                        // INT8: OpenVINO chạy kernel INT8 riêng, khác ORT QDQ; dùng ngưỡng fp32-vs-int8 làm sàn.
                        var floor = p is "int8" ? 0.99 : thr;
                        lines.Add(new CheckLine(stem, "osnet", p, minCos >= floor, string.Create(CultureInfo.InvariantCulture, $"cosine min={minCos:0.00000} (ngưỡng {floor})")));
                    }
                }

                log?.Write('.');
            }

            log?.WriteLine();
            return lines;
        }
        finally
        {
            foreach (var d in dets.Values)
            {
                d.Dispose();
            }

            foreach (var e in embs.Values)
            {
                e.Dispose();
            }
        }
    }

#pragma warning restore MA0051

    public static string Format(IReadOnlyList<CheckLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{(l.Ok ? "OK " : "SAI")}  {l.Image,-14} {l.Step,-10} {l.Precision,-5} {l.Detail}\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"{lines.Count(l => l.Ok)}/{lines.Count} đạt\n");
        return sb.ToString();
    }

    private static string? Model(JsonElement manifest, string key, string modelsRoot, List<CheckLine> lines)
    {
        var m = manifest.GetProperty("models").GetProperty(key);
        var dir = Path.Combine(modelsRoot, m.GetProperty("dir").GetString()!.Replace("models/", "", StringComparison.Ordinal));
        if (!File.Exists(Path.Combine(dir, "model.onnx")))
        {
            lines.Add(new CheckLine("-", "model", key, false, $"thiếu {dir}"));
            return null;
        }

        var want = m.GetProperty("model_onnx_sha256").GetString();
        var have = ModelPackage.Sha256(Path.Combine(dir, "model.onnx"));
        if (!string.Equals(want, have, StringComparison.OrdinalIgnoreCase))
        {
            lines.Add(new CheckLine("-", "model", key, true, $"bỏ qua: model.onnx khác tham chiếu ({have[..12]} ≠ {want?[..12]}), sinh tham chiếu riêng bằng reference.make_reference --out"));
            return null;
        }

        return dir;
    }

    private static double TolOr(JsonElement tol, string key, double fallback) =>
        tol.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.Number ? v.GetDouble() : fallback;

    private static (double All, double Box, double Prob) RawDiff(ReadOnlySpan<float> raw, int[] rows, float[] vals)
    {
        const int C = YoloxDetector.Cols;
        double all = 0, box = 0, prob = 0;
        for (var k = 0; k < rows.Length; k++)
        {
            var refRow = vals.AsSpan(k * C, C);
            var maxCls = 0f;
            for (var c = 5; c < C; c++)
            {
                maxCls = Math.Max(maxCls, refRow[c]);
            }

            var scored = refRow[4] * maxCls > 0.1;
            for (var c = 0; c < C; c++)
            {
                var d = Math.Abs(raw[(rows[k] * C) + c] - refRow[c]);
                all = Math.Max(all, d);
                if (c < 4)
                {
                    box = scored ? Math.Max(box, d) : box;
                }
                else
                {
                    prob = Math.Max(prob, d);
                }
            }
        }

        return (all, box, prob);
    }

    private static (int Max, double Frac1, double Frac2) Diff(byte[] a, byte[] b)
    {
        int max = 0, n1 = 0, n2 = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var d = Math.Abs(a[i] - b[i]);
            max = Math.Max(max, d);
            n1 += d > 1 ? 1 : 0;
            n2 += d > 2 ? 1 : 0;
        }

        return (max, (double)n1 / a.Length, (double)n2 / a.Length);
    }
}
