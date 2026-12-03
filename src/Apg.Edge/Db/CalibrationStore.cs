using System.Text.Json;
using Apg.Core.Geometry;
using Apg.Edge.Api;
using Apg.Edge.Json;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>Bảng calibration (1 dòng/camera) và cột zone.points_ground tính lại sau mỗi lần hiệu chỉnh hoặc sửa vùng.</summary>
public sealed class CalibrationStore(Database db, TimeProvider time)
{
    public CalibrationDto Save(string cameraId, CalibrationIn input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (pts, w, d) = Parse(input);
        var r = Calibration.Compute(pts, w, d);
        var now = time.GetUtcNow();
        using (var c = db.Open())
        {
            c.Execute(
                """
                INSERT INTO calibration (camera_id, points_img, distances_m, homography, reproj_error_m, created_at)
                VALUES (@cameraId, @pts, @dist, @h, @err, @now)
                ON CONFLICT(camera_id) DO UPDATE SET points_img = excluded.points_img, distances_m = excluded.distances_m,
                  homography = excluded.homography, reproj_error_m = excluded.reproj_error_m, created_at = excluded.created_at
                """,
                new
                {
                    cameraId, pts = JsonSerializer.Serialize(input.PointsImg), dist = JsonSerializer.Serialize(input.DistancesM, ApiJson.Options),
                    h = JsonSerializer.Serialize(r.ImageToGround.Matrix), err = r.ReprojErrorM, now = Database.Iso(now),
                });
        }

        UpdateGroundPoints(cameraId);
        return ToDto(cameraId, input, r, now);
    }

    public CalibrationDto? Get(string cameraId)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(string PointsImg, string DistancesM, string CreatedAt)?>(
            "SELECT points_img, distances_m, created_at FROM calibration WHERE camera_id = @cameraId", new { cameraId });
        if (row is not { } r)
        {
            return null;
        }

        var input = new CalibrationIn(JsonSerializer.Deserialize<double[][]>(r.PointsImg)!, JsonSerializer.Deserialize<List<DistanceIn>>(r.DistancesM, ApiJson.Options)!);
        var (pts, w, d) = Parse(input);
        return ToDto(cameraId, input, Calibration.Compute(pts, w, d), DateTimeOffset.Parse(r.CreatedAt, System.Globalization.CultureInfo.InvariantCulture));
    }

    public Homography? ImageToGround(string cameraId)
    {
        using var c = db.Open();
        var h = c.QuerySingleOrDefault<string>("SELECT homography FROM calibration WHERE camera_id = @cameraId", new { cameraId });
        return h is null ? null : Homography.FromMatrix(JsonSerializer.Deserialize<double[]>(h)!);
    }

    public bool Delete(string cameraId)
    {
        using var c = db.Open();
        var n = c.Execute("DELETE FROM calibration WHERE camera_id = @cameraId", new { cameraId });
        c.Execute("UPDATE zone SET points_ground = NULL WHERE camera_id = @cameraId", new { cameraId });
        return n > 0;
    }

    public ISet<string> CalibratedCameras()
    {
        using var c = db.Open();
        return c.Query<string>("SELECT camera_id FROM calibration").ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Chiếu mọi vùng của camera ra mét (zone.points_ground) theo hiệu chỉnh hiện có.</summary>
    public void UpdateGroundPoints(string cameraId)
    {
        var h = ImageToGround(cameraId);
        using var c = db.Open();
        var zones = c.Query<(string Id, string PointsImg)>("SELECT id, points_img FROM zone WHERE camera_id = @cameraId", new { cameraId }).ToList();
        foreach (var (id, img) in zones)
        {
            string? ground = null;
            if (h is not null)
            {
                var pts = JsonSerializer.Deserialize<double[][]>(img)!;
                ground = JsonSerializer.Serialize(pts.Select(p => h.InFront(new Pt(p[0], p[1]))
                    ? (double[])[Math.Round(h.Apply(new Pt(p[0], p[1])).X, 3), Math.Round(h.Apply(new Pt(p[0], p[1])).Y, 3)]
                    : null).ToList());
            }

            c.Execute("UPDATE zone SET points_ground = @ground WHERE id = @id", new { ground, id });
        }
    }

    private static (Pt[] Points, double Width, double Depth) Parse(CalibrationIn input)
    {
        if (input.PointsImg is not { Length: 4 } || input.PointsImg.Any(p => p.Length != 2))
        {
            throw new ArgumentException("Cần đúng 4 điểm [x, y].", nameof(input));
        }

        double? Dist(int a, int b) => input.DistancesM.FirstOrDefault(d => (d.From == a && d.To == b) || (d.From == b && d.To == a))?.Meters;
        var w = Dist(1, 2) ?? Dist(3, 4) ?? throw new ArgumentException("Thiếu khoảng cách cạnh 1→2 (ngang).", nameof(input));
        var d = Dist(2, 3) ?? Dist(1, 4) ?? throw new ArgumentException("Thiếu khoảng cách cạnh 2→3 (sâu).", nameof(input));
        return ([.. input.PointsImg.Select(p => new Pt(p[0], p[1]))], w, d);
    }

    private static CalibrationDto ToDto(string cameraId, CalibrationIn input, CalibrationResult r, DateTimeOffset at) => new(
        cameraId, input.PointsImg, input.DistancesM, [.. r.ImageToGround.Matrix.Select(v => Math.Round(v, 9))],
        Math.Round(r.ReprojErrorM, 4), EnumText.Snake(r.Quality), r.Warnings,
        [.. r.GridImage.Select(l => l.Select(p => new[] { p.X, p.Y }).ToArray())], at);
}
