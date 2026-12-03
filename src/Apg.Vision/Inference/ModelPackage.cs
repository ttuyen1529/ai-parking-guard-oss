using System.Security.Cryptography;
using System.Text.Json;

namespace Apg.Vision.Inference;

/// <summary>
/// Thư mục <c>models/&lt;tên&gt;/&lt;phiên bản&gt;/</c> do research/ sinh (docs/tech/03 mục 3.8): <c>model.xml</c>, <c>model.bin</c>,
/// <c>model.onnx</c>, <c>meta.json</c>. Kiểm SHA-256 của IR trước khi nạp.
/// </summary>
public sealed class ModelPackage
{
    private ModelPackage(string dir, JsonElement meta)
    {
        Dir = dir;
        Meta = meta;
    }

    public string Dir { get; }

    public JsonElement Meta { get; }

    public string ModelXml => Path.Combine(Dir, "model.xml");

    public string Name => Meta.TryGetProperty("name", out var n) ? n.GetString() ?? Dir : Path.GetFileName(Dir);

    public static ModelPackage Open(string dir, bool verify = true)
    {
        var metaPath = Path.Combine(dir, "meta.json");
        if (!File.Exists(metaPath))
        {
            throw new FileNotFoundException($"Không thấy {metaPath}. Sinh mô hình bằng research/ (export, quantize) trước.", metaPath);
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
        var pkg = new ModelPackage(dir, doc.RootElement.Clone());
        if (verify)
        {
            pkg.Verify();
        }

        return pkg;
    }

    public void Verify()
    {
        var files = Meta.GetProperty("files");
        foreach (var name in new[] { "model.xml", "model.bin" })
        {
            var expected = files.GetProperty(name).GetProperty("sha256").GetString();
            var actual = Sha256(Path.Combine(Dir, name));
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{name} ở {Dir} sai SHA-256 (meta {expected}, file {actual}).");
            }
        }
    }

    public static string Sha256(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }
}
