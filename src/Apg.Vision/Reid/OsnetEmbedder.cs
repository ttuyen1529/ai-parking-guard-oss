using Apg.Vision.Imaging;
using Apg.Vision.Inference;

namespace Apg.Vision.Reid;

/// <summary>OSNet x0.25: crop người → resize thẳng 128×256 → RGB chuẩn hóa ImageNet → embedding 512 chiều đã chuẩn hóa L2.</summary>
public sealed class OsnetEmbedder : IDisposable
{
    public const int Dim = 512;

    private readonly IInferenceBackend _backend;
    private readonly BgrImage _resized = new(ImageOps.OsnetW, ImageOps.OsnetH);
    private readonly float[] _input = new float[3 * ImageOps.OsnetW * ImageOps.OsnetH];

    public OsnetEmbedder(IInferenceBackend backend) => _backend = backend;

    public static OsnetEmbedder Open(string modelDir, string device = "CPU", int? threads = null, string? precision = null)
    {
        var pkg = ModelPackage.Open(modelDir);
        return new OsnetEmbedder(new OpenVinoNativeBackend(pkg.ModelXml, [1, 3, ImageOps.OsnetH, ImageOps.OsnetW], device, threads, precision));
    }

    public string Description => _backend.Description;

    public float[] Embed(BgrImage crop)
    {
        ArgumentNullException.ThrowIfNull(crop);
        var src = crop;
        if (crop.Width != ImageOps.OsnetW || crop.Height != ImageOps.OsnetH)
        {
            ImageOps.Resize(crop, _resized);
            src = _resized;
        }

        ImageOps.ToOsnetTensor(src, _input);
        var e = new float[Dim];
        _backend.Infer(_input, e);
        return e;
    }

    public static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        return dot / Math.Sqrt(na * nb);
    }

    public void Dispose() => _backend.Dispose();
}
