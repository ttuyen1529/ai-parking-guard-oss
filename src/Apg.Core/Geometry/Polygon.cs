namespace Apg.Core.Geometry;

/// <summary>Điểm trên ảnh, chuẩn hóa 0..1 theo khung (bảng <c>zone.points_img</c>).</summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
public readonly record struct Pt(double X, double Y);

/// <summary>Hình học phẳng cho vùng/vạch vẽ trên ảnh camera.</summary>
public static class Polygon
{
    /// <summary>Diện tích (công thức shoelace), luôn dương.</summary>
    public static double Area(IReadOnlyList<Pt> p)
    {
        ArgumentNullException.ThrowIfNull(p);
        double a = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var j = (i + 1) % p.Count;
            a += (p[i].X * p[j].Y) - (p[j].X * p[i].Y);
        }

        return Math.Abs(a) / 2;
    }

    /// <summary>Đa giác đơn: không có hai cạnh không kề nhau cắt nhau.</summary>
    public static bool IsSimple(IReadOnlyList<Pt> p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var n = p.Count;
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                // Bỏ cạnh kề (chung đỉnh).
                if (j == i + 1 || (i == 0 && j == n - 1))
                {
                    continue;
                }

                if (SegmentsIntersect(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    public static bool IsConvex(IReadOnlyList<Pt> p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var sign = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var c = Cross(p[i], p[(i + 1) % p.Count], p[(i + 2) % p.Count]);
            if (Math.Abs(c) < 1e-12)
            {
                continue;
            }

            var s = Math.Sign(c);
            if (sign != 0 && s != sign)
            {
                return false;
            }

            sign = s;
        }

        return true;
    }

    /// <summary>
    /// Diện tích giao của hai đa giác, cắt bằng Sutherland–Hodgman. Chính xác khi <paramref name="clip"/> lồi
    /// (ô đỗ thường là tứ giác lồi); với đa giác lõm chỉ là ước lượng.
    /// </summary>
    public static double IntersectionArea(IReadOnlyList<Pt> subject, IReadOnlyList<Pt> clip)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(clip);
        var output = subject.ToList();
        var ccw = SignedArea(clip) > 0;
        for (var i = 0; i < clip.Count && output.Count > 0; i++)
        {
            var a = clip[i];
            var b = clip[(i + 1) % clip.Count];
            var input = output;
            output = [];
            for (var k = 0; k < input.Count; k++)
            {
                var cur = input[k];
                var prev = input[(k + input.Count - 1) % input.Count];
                var curIn = Inside(a, b, cur, ccw);
                var prevIn = Inside(a, b, prev, ccw);
                if (curIn)
                {
                    if (!prevIn)
                    {
                        output.Add(LineIntersection(prev, cur, a, b));
                    }

                    output.Add(cur);
                }
                else if (prevIn)
                {
                    output.Add(LineIntersection(prev, cur, a, b));
                }
            }
        }

        return output.Count < 3 ? 0 : Area(output);
    }

    public static bool SegmentsIntersect(Pt p1, Pt p2, Pt p3, Pt p4)
    {
        var d1 = Cross(p3, p4, p1);
        var d2 = Cross(p3, p4, p2);
        var d3 = Cross(p1, p2, p3);
        var d4 = Cross(p1, p2, p4);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))
        {
            return true;
        }

        return (d1 == 0 && OnSegment(p3, p4, p1)) || (d2 == 0 && OnSegment(p3, p4, p2))
            || (d3 == 0 && OnSegment(p1, p2, p3)) || (d4 == 0 && OnSegment(p1, p2, p4));
    }

    private static double SignedArea(IReadOnlyList<Pt> p)
    {
        double a = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var j = (i + 1) % p.Count;
            a += (p[i].X * p[j].Y) - (p[j].X * p[i].Y);
        }

        return a / 2;
    }

    private static double Cross(Pt o, Pt a, Pt b) => ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));

    private static bool OnSegment(Pt a, Pt b, Pt p) =>
        Math.Min(a.X, b.X) <= p.X && p.X <= Math.Max(a.X, b.X) && Math.Min(a.Y, b.Y) <= p.Y && p.Y <= Math.Max(a.Y, b.Y);

    private static bool Inside(Pt a, Pt b, Pt p, bool ccw) => ccw ? Cross(a, b, p) >= 0 : Cross(a, b, p) <= 0;

    private static Pt LineIntersection(Pt p1, Pt p2, Pt p3, Pt p4)
    {
        var a1 = p2.Y - p1.Y;
        var b1 = p1.X - p2.X;
        var c1 = (a1 * p1.X) + (b1 * p1.Y);
        var a2 = p4.Y - p3.Y;
        var b2 = p3.X - p4.X;
        var c2 = (a2 * p3.X) + (b2 * p3.Y);
        var det = (a1 * b2) - (a2 * b1);
        return Math.Abs(det) < 1e-15 ? p2 : new Pt(((b2 * c1) - (b1 * c2)) / det, ((a1 * c2) - (a2 * c1)) / det);
    }
}
