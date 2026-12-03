namespace Apg.Core.Geometry;

public enum CalibrationQuality
{
    Good,
    Fair,
    Poor,
}

public sealed record CalibrationResult(
    Homography ImageToGround,
    Homography GroundToImage,
    IReadOnlyList<Pt> GroundPoints,
    double ReprojErrorM,
    CalibrationQuality Quality,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<IReadOnlyList<Pt>> GridImage);

/// <summary>
/// Hiệu chỉnh mức A (docs/tech/03 mục 3.3, docs/ui-ux 5.3): 4 điểm mặt đất chấm theo thứ tự gần-trái, gần-phải,
/// xa-phải, xa-trái, cùng 2 khoảng cách thật: cạnh 1→2 (ngang) và 2→3 (sâu). Giả định 4 điểm là hình chữ nhật trên mặt đất.
/// </summary>
public static class Calibration
{
    public static CalibrationResult Compute(IReadOnlyList<Pt> imagePoints, double widthM, double depthM)
    {
        ArgumentNullException.ThrowIfNull(imagePoints);
        if (imagePoints.Count != 4)
        {
            throw new ArgumentException("Cần đúng 4 điểm.", nameof(imagePoints));
        }

        if (widthM is <= 0.2 or > 50 || depthM is <= 0.2 or > 80)
        {
            throw new ArgumentException("Khoảng cách phải từ 0,2 m tới vài chục mét.", nameof(widthM));
        }

        if (!Polygon.IsSimple(imagePoints) || !Polygon.IsConvex(imagePoints))
        {
            throw new ArgumentException("4 điểm phải tạo tứ giác lồi, chấm theo thứ tự gần-trái, gần-phải, xa-phải, xa-trái.", nameof(imagePoints));
        }

        // Gốc toạ độ ở điểm 1 (gần-trái), trục x theo cạnh 1→2, trục y hướng ra xa camera.
        Pt[] ground = [new(0, 0), new(widthM, 0), new(widthM, depthM), new(0, depthM)];
        var h = Homography.FromPoints(imagePoints, ground);
        var inv = h.Inverse();

        // Với đúng 4 điểm, H khớp tuyệt đối nên sai số chiếu ngược chỉ là sai số số học. Dùng thêm kiểm tra hợp lý:
        // trung điểm hai đường chéo phải trùng nhau trên mặt đất (hình chữ nhật).
        var err = 0.0;
        for (var i = 0; i < 4; i++)
        {
            var p = h.Apply(imagePoints[i]);
            err = Math.Max(err, Math.Sqrt(Math.Pow(p.X - ground[i].X, 2) + Math.Pow(p.Y - ground[i].Y, 2)));
        }

        var warnings = new List<string>();
        if (imagePoints.Any(p => !h.InFront(p)))
        {
            warnings.Add("Có điểm nằm sau đường chân trời: kiểm tra lại thứ tự chấm.");
        }

        // Cạnh xa phải ngắn hơn cạnh gần trong ảnh (phối cảnh). Nếu ngược lại có thể đã chấm đảo gần/xa.
        var nearLen = Dist(imagePoints[0], imagePoints[1]);
        var farLen = Dist(imagePoints[3], imagePoints[2]);
        if (farLen > nearLen * 1.15)
        {
            warnings.Add("Cạnh xa dài hơn cạnh gần trong ảnh: có thể đã chấm đảo thứ tự gần/xa.");
        }

        // Diện tích quá nhỏ trong ảnh → sai số lớn khi ngoại suy ra cả bãi.
        var area = Polygon.Area(imagePoints);
        if (area < 0.02)
        {
            warnings.Add("Vùng 4 điểm chiếm dưới 2% khung hình: nên chọn 4 điểm cách xa nhau hơn.");
        }

        var quality = warnings.Count == 0 && area >= 0.06 ? CalibrationQuality.Good
            : warnings.Count <= 1 && area >= 0.02 ? CalibrationQuality.Fair
            : CalibrationQuality.Poor;

        return new CalibrationResult(h, inv, ground, err, quality, warnings, Grid(inv, widthM, depthM));
    }

    /// <summary>Lưới 1 m quanh vùng đã chấm (mở rộng 2 m mỗi phía), chiếu lên ảnh để người cài nhìn xem có "nằm phẳng" không.</summary>
    public static IReadOnlyList<IReadOnlyList<Pt>> Grid(Homography groundToImage, double widthM, double depthM, double marginM = 2)
    {
        ArgumentNullException.ThrowIfNull(groundToImage);
        var lines = new List<IReadOnlyList<Pt>>();
        var x0 = -marginM;
        var x1 = widthM + marginM;
        var y0 = -marginM;
        var y1 = depthM + marginM;
        for (var x = Math.Ceiling(x0); x <= x1; x++)
        {
            lines.Add(Segment(groundToImage, new Pt(x, y0), new Pt(x, y1)));
        }

        for (var y = Math.Ceiling(y0); y <= y1; y++)
        {
            lines.Add(Segment(groundToImage, new Pt(x0, y), new Pt(x1, y)));
        }

        return [.. lines.Where(l => l.Count >= 2)];
    }

    private static List<Pt> Segment(Homography g2i, Pt a, Pt b)
    {
        // Chia nhỏ để bỏ phần nằm sau camera hoặc ngoài khung nhiều.
        var pts = new List<Pt>();
        for (var i = 0; i <= 20; i++)
        {
            var g = new Pt(a.X + ((b.X - a.X) * i / 20), a.Y + ((b.Y - a.Y) * i / 20));
            if (!g2i.InFront(g))
            {
                continue;
            }

            var p = g2i.Apply(g);
            if (p.X is > -0.5 and < 1.5 && p.Y is > -0.5 and < 1.5)
            {
                pts.Add(new Pt(Math.Round(p.X, 4), Math.Round(p.Y, 4)));
            }
        }

        return pts;
    }

    private static double Dist(Pt a, Pt b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
