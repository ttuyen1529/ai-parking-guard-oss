using Apg.Core.Geometry;

namespace Apg.Vision.Imaging;

/// <summary>
/// Vùng <c>privacy_mask</c> (docs/tech/06, zone.kind): tô đen điểm ảnh ngay sau giải mã, trước AI, ảnh chụp, crop và clip.
/// Đa giác theo toạ độ chuẩn hóa 0..1 của khung, nên dùng được cho mọi độ phân giải; mặt nạ điểm ảnh tính một lần cho mỗi kích thước.
/// </summary>
public sealed class PrivacyMask
{
    private readonly IReadOnlyList<IReadOnlyList<Pt>> _polygons;
    private (int W, int H, int[] Spans)? _cache; // mỗi hàng: các cặp [x0, x1) cần tô đen, -1 kết thúc

    public PrivacyMask(IEnumerable<IReadOnlyList<Pt>> polygons)
    {
        ArgumentNullException.ThrowIfNull(polygons);
        _polygons = [.. polygons.Where(p => p.Count >= 3)];
    }

    public bool IsEmpty => _polygons.Count == 0;

    public int Count => _polygons.Count;

    /// <summary>Điểm ảnh (x, y) của khung W×H có bị che không (lấy tâm điểm ảnh).</summary>
    public bool Covers(int x, int y, int w, int h)
    {
        var p = new Pt((x + 0.5) / w, (y + 0.5) / h);
        return _polygons.Any(poly => Inside(poly, p));
    }

    /// <summary>Tô đen vùng che trên khung BGR (tại chỗ).</summary>
    public void Apply(BgrImage img)
    {
        ArgumentNullException.ThrowIfNull(img);
        if (IsEmpty)
        {
            return;
        }

        var spans = Spans(img.Width, img.Height);
        var stride = img.Width * 2 + 1;
        for (var y = 0; y < img.Height; y++)
        {
            for (var k = y * stride; spans[k] >= 0; k += 2)
            {
                Array.Clear(img.Data, ((y * img.Width) + spans[k]) * 3, (spans[k + 1] - spans[k]) * 3);
            }
        }
    }

    /// <summary>Ảnh RGBA W×H để phủ lên clip bằng ffmpeg <c>overlay</c>: đen đặc ở vùng che, trong suốt ở chỗ khác.</summary>
    public byte[] ToRgbaOverlay(int w, int h)
    {
        var buf = new byte[w * h * 4];
        var spans = Spans(w, h);
        var stride = w * 2 + 1;
        for (var y = 0; y < h; y++)
        {
            for (var k = y * stride; spans[k] >= 0; k += 2)
            {
                for (var x = spans[k]; x < spans[k + 1]; x++)
                {
                    buf[((y * w) + x) * 4 + 3] = 255; // RGB = 0 (đen), alpha đặc
                }
            }
        }

        return buf;
    }

    private int[] Spans(int w, int h)
    {
        if (_cache is { } c && c.W == w && c.H == h)
        {
            return c.Spans;
        }

        var stride = w * 2 + 1;
        var spans = new int[stride * h];
        for (var y = 0; y < h; y++)
        {
            var k = y * stride;
            var start = -1;
            for (var x = 0; x <= w; x++)
            {
                var covered = x < w && Covers(x, y, w, h);
                if (covered && start < 0)
                {
                    start = x;
                }
                else if (!covered && start >= 0)
                {
                    spans[k++] = start;
                    spans[k++] = x;
                    start = -1;
                }
            }

            spans[k] = -1;
        }

        _cache = (w, h, spans);
        return spans;
    }

    /// <summary>Điểm trong đa giác (tia ngang, chẵn-lẻ).</summary>
    private static bool Inside(IReadOnlyList<Pt> poly, Pt p)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y)
                && p.X < ((poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y)) + poly[i].X)
            {
                inside = !inside;
            }
        }

        return inside;
    }
}
