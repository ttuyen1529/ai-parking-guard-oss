namespace Apg.Core.Geometry;

/// <summary>
/// Phép chiếu phẳng 3×3 từ ảnh (toạ độ chuẩn hóa 0..1) sang mặt đất (mét) và ngược lại (docs/tech/03 mục 3.3).
/// Dựng từ đúng 4 cặp điểm bằng cách giải hệ 8×8 (DLT), không cần OpenCV. Ma trận lưu đã chuẩn hóa độ lớn,
/// dấu chọn sao cho w &gt; 0 với điểm trước camera.
/// </summary>
public sealed class Homography
{
    private readonly double[] _h; // hàng 3×3

    private Homography(double[] h) => _h = h;

    public IReadOnlyList<double> Matrix => _h;

    public static Homography FromMatrix(IReadOnlyList<double> m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (m.Count != 9)
        {
            throw new ArgumentException("Ma trận phải có 9 phần tử.", nameof(m));
        }

        return new Homography([.. m]);
    }

    /// <summary>Dựng H sao cho H·src[i] ≈ dst[i]. Ném <see cref="ArgumentException"/> khi 3 điểm thẳng hàng (suy biến).</summary>
    public static Homography FromPoints(IReadOnlyList<Pt> src, IReadOnlyList<Pt> dst)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        if (src.Count != 4 || dst.Count != 4)
        {
            throw new ArgumentException("Cần đúng 4 cặp điểm.", nameof(src));
        }

        if (HasCollinearTriple(src) || HasCollinearTriple(dst))
        {
            throw new ArgumentException("Các điểm suy biến (có 3 điểm gần thẳng hàng hoặc trùng nhau).", nameof(src));
        }

        // Dời gốc ảnh về trọng tâm 4 điểm trước khi giải: nếu giữ gốc ở góc ảnh, phần tử h33 có thể bằng 0
        // (đường chân trời đi qua gốc) làm hệ h33 = 1 suy biến. Trọng tâm luôn nằm trước camera nên an toàn.
        var cx = src.Average(p => p.X);
        var cy = src.Average(p => p.Y);
        var a = new double[8, 9];
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = (src[i].X - cx, src[i].Y - cy);
            var (u, v) = (dst[i].X, dst[i].Y);
            double[] r1 = [x, y, 1, 0, 0, 0, -u * x, -u * y, u];
            double[] r2 = [0, 0, 0, x, y, 1, -v * x, -v * y, v];
            for (var j = 0; j < 9; j++)
            {
                a[2 * i, j] = r1[j];
                a[(2 * i) + 1, j] = r2[j];
            }
        }

        var hp = Solve(a) ?? throw new ArgumentException("Các điểm suy biến (có 3 điểm gần thẳng hàng hoặc trùng nhau).", nameof(src));
        double[] m = [.. hp, 1];

        // H = H' · T, với T dời (x, y) → (x − cx, y − cy).
        double[] h =
        [
            m[0], m[1], m[2] - (m[0] * cx) - (m[1] * cy),
            m[3], m[4], m[5] - (m[3] * cx) - (m[4] * cy),
            m[6], m[7], m[8] - (m[6] * cx) - (m[7] * cy),
        ];
        return new Homography(Normalize(h, cx, cy));
    }

    private static bool HasCollinearTriple(IReadOnlyList<Pt> p)
    {
        var scale = Math.Max(1e-9, Polygon.Area(p));
        for (var i = 0; i < 4; i++)
        {
            var a = p[(i + 1) % 4];
            var b = p[(i + 2) % 4];
            var c = p[(i + 3) % 4];
            var tri = Math.Abs(((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X))) / 2;
            if (tri < 1e-6 || tri < scale * 0.01)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Chuẩn hóa độ lớn và dấu sao cho w &gt; 0 ở phía trước camera (tại trọng tâm điểm hiệu chỉnh).</summary>
    private static double[] Normalize(double[] h, double cx, double cy)
    {
        var norm = Math.Sqrt(h.Sum(v => v * v));
        var w = (h[6] * cx) + (h[7] * cy) + h[8];
        var s = (w < 0 ? -1 : 1) / norm;
        return [.. h.Select(v => v * s)];
    }

    public Pt Apply(Pt p)
    {
        var w = (_h[6] * p.X) + (_h[7] * p.Y) + _h[8];
        return new Pt(((_h[0] * p.X) + (_h[1] * p.Y) + _h[2]) / w, ((_h[3] * p.X) + (_h[4] * p.Y) + _h[5]) / w);
    }

    /// <summary>Điểm nằm "sau" đường chân trời (w ≤ 0) thì phép chiếu vô nghĩa.</summary>
    public bool InFront(Pt p) => (_h[6] * p.X) + (_h[7] * p.Y) + _h[8] > 0;

    public Homography Inverse()
    {
        var m = _h;
        var det = (m[0] * ((m[4] * m[8]) - (m[5] * m[7]))) - (m[1] * ((m[3] * m[8]) - (m[5] * m[6]))) + (m[2] * ((m[3] * m[7]) - (m[4] * m[6])));
        if (Math.Abs(det) < 1e-15)
        {
            throw new InvalidOperationException("Ma trận suy biến.");
        }

        double[] inv =
        [
            ((m[4] * m[8]) - (m[5] * m[7])) / det, ((m[2] * m[7]) - (m[1] * m[8])) / det, ((m[1] * m[5]) - (m[2] * m[4])) / det,
            ((m[5] * m[6]) - (m[3] * m[8])) / det, ((m[0] * m[8]) - (m[2] * m[6])) / det, ((m[2] * m[3]) - (m[0] * m[5])) / det,
            ((m[3] * m[7]) - (m[4] * m[6])) / det, ((m[1] * m[6]) - (m[0] * m[7])) / det, ((m[0] * m[4]) - (m[1] * m[3])) / det,
        ];
        // Dấu: một điểm mặt đất trước camera (ảnh của trọng tâm qua H) phải cho w > 0.
        var norm = Math.Sqrt(inv.Sum(v => v * v));
        var probe = Apply(new Pt(0.5, 0.9));
        var w = (inv[6] * probe.X) + (inv[7] * probe.Y) + inv[8];
        var s = (w < 0 ? -1 : 1) / norm;
        return new Homography([.. inv.Select(v => v * s)]);
    }

    /// <summary>Khử Gauss có chọn trụ cho hệ 8 ẩn (cột 9 là vế phải).</summary>
    private static double[]? Solve(double[,] a)
    {
        const int n = 8;
        for (var c = 0; c < n; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < n; r++)
            {
                if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c]))
                {
                    pivot = r;
                }
            }

            if (Math.Abs(a[pivot, c]) < 1e-12)
            {
                return null;
            }

            if (pivot != c)
            {
                for (var j = 0; j <= n; j++)
                {
                    (a[c, j], a[pivot, j]) = (a[pivot, j], a[c, j]);
                }
            }

            for (var r = 0; r < n; r++)
            {
                if (r == c)
                {
                    continue;
                }

                var f = a[r, c] / a[c, c];
                for (var j = c; j <= n; j++)
                {
                    a[r, j] -= f * a[c, j];
                }
            }
        }

        var x = new double[n];
        for (var i = 0; i < n; i++)
        {
            x[i] = a[i, n] / a[i, i];
        }

        return x;
    }
}
