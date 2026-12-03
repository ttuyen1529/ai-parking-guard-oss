using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Apg.Vision.Reference;

/// <summary>Đọc tối thiểu .npz (zip các .npy) của numpy: float32 '&lt;f4' và int32 '&lt;i4', C-order.</summary>
public static partial class Npz
{
    public sealed record Array(int[] Shape, float[]? F32, int[]? I32);

    public static IReadOnlyDictionary<string, Array> Read(string path)
    {
        var res = new Dictionary<string, Array>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            res[Path.GetFileNameWithoutExtension(e.Name)] = ParseNpy(ms.ToArray());
        }

        return res;
    }

    private static Array ParseNpy(byte[] b)
    {
        if (b.Length < 10 || b[0] != 0x93 || !string.Equals(Encoding.ASCII.GetString(b, 1, 5), "NUMPY", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Không phải .npy");
        }

        int major = b[6], hlen, off;
        if (major == 1)
        {
            hlen = BitConverter.ToUInt16(b, 8);
            off = 10;
        }
        else
        {
            hlen = (int)BitConverter.ToUInt32(b, 8);
            off = 12;
        }

        var header = Encoding.ASCII.GetString(b, off, hlen);
        var descr = DescrRe().Match(header).Groups["v"].Value;
        if (header.Contains("'fortran_order': True", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Không hỗ trợ fortran_order");
        }

        var shapeTxt = ShapeRe().Match(header).Groups["v"].Value;
        var shape = shapeTxt.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var n = shape.Aggregate(1, (a, c) => a * c);
        var data = b.AsSpan(off + hlen);
        return descr switch
        {
            "<f4" => new Array(shape, System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(data)[..n].ToArray(), null),
            "<i4" => new Array(shape, null, System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(data)[..n].ToArray()),
            _ => throw new InvalidDataException($"Kiểu {descr} chưa hỗ trợ"),
        };
    }

    [GeneratedRegex("'descr':\\s*'(?<v>[^']+)'", RegexOptions.None, 1000)]
    private static partial Regex DescrRe();

    [GeneratedRegex("'shape':\\s*\\((?<v>[^)]*)\\)", RegexOptions.None, 1000)]
    private static partial Regex ShapeRe();
}
