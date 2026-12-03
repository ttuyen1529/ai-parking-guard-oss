namespace Apg.Core.Geometry;

public sealed record ZoneInput(string Kind, string? Label, IReadOnlyList<Pt> Points, string? OutDirection, string? NvrRuleId, int? DepthOrder);

public sealed record ZoneProblem(int Index, string Code, string Message);

/// <summary>
/// Kiểm vùng trước khi lưu (06 mục 6.5, PUT /cameras/{id}/zones): đa giác hợp lệ, vạch có hướng,
/// ô đỗ không chồng nhau quá 20% diện tích ô nhỏ hơn.
/// </summary>
public static class ZoneRules
{
    public static readonly IReadOnlySet<string> PolygonKinds =
        new HashSet<string>(StringComparer.Ordinal) { "parking_area", "slot", "exclude", "privacy_mask", "road", "staff_door" };

    public static readonly IReadOnlySet<string> LineKinds =
        new HashSet<string>(StringComparer.Ordinal) { "exit_line", "door_line" };

    public const double MaxSlotOverlap = 0.20;

    public static IReadOnlyList<ZoneProblem> Validate(IReadOnlyList<ZoneInput> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        var problems = new List<ZoneProblem>();
        for (var i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            if (z.Points.Any(p => double.IsNaN(p.X) || double.IsNaN(p.Y) || p.X < 0 || p.X > 1 || p.Y < 0 || p.Y > 1))
            {
                problems.Add(new ZoneProblem(i, "point_out_of_frame", "Tọa độ phải nằm trong khung ảnh (0..1)."));
                continue;
            }

            if (LineKinds.Contains(z.Kind))
            {
                if (z.Points.Count != 2)
                {
                    problems.Add(new ZoneProblem(i, "line_needs_two_points", "Vạch cần đúng 2 điểm."));
                }
                else if (Math.Abs(z.Points[0].X - z.Points[1].X) + Math.Abs(z.Points[0].Y - z.Points[1].Y) < 0.02)
                {
                    problems.Add(new ZoneProblem(i, "line_too_short", "Vạch quá ngắn."));
                }

                if (z.OutDirection is not ("left" or "right"))
                {
                    problems.Add(new ZoneProblem(i, "line_needs_direction", "Vạch cần chỉ rõ phía \"ra ngoài\" (left hoặc right so với chiều vẽ)."));
                }
            }
            else if (PolygonKinds.Contains(z.Kind))
            {
                if (z.Points.Count < 3)
                {
                    problems.Add(new ZoneProblem(i, "polygon_needs_three_points", "Vùng cần ít nhất 3 điểm."));
                }
                else if (!Polygon.IsSimple(z.Points))
                {
                    problems.Add(new ZoneProblem(i, "polygon_self_intersects", "Các cạnh của vùng cắt nhau."));
                }
                else if (Polygon.Area(z.Points) < 0.0005)
                {
                    problems.Add(new ZoneProblem(i, "polygon_too_small", "Vùng quá nhỏ."));
                }
            }
            else
            {
                problems.Add(new ZoneProblem(i, "zone_kind_unknown", $"Loại vùng '{z.Kind}' không hợp lệ."));
            }
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        var slots = zones.Select((z, i) => (z, i)).Where(t => string.Equals(t.z.Kind, "slot", StringComparison.Ordinal)).ToList();
        for (var a = 0; a < slots.Count; a++)
        {
            for (var b = a + 1; b < slots.Count; b++)
            {
                var inter = Polygon.IntersectionArea(slots[a].z.Points, slots[b].z.Points);
                var smaller = Math.Min(Polygon.Area(slots[a].z.Points), Polygon.Area(slots[b].z.Points));
                if (smaller > 0 && inter / smaller > MaxSlotOverlap)
                {
                    problems.Add(new ZoneProblem(slots[b].i, "slots_overlap",
                        $"Ô {slots[b].z.Label ?? "?"} chồng lên ô {slots[a].z.Label ?? "?"} {Math.Round(inter / smaller * 100)}% (tối đa 20%)."));
                }
            }
        }

        return problems;
    }
}
