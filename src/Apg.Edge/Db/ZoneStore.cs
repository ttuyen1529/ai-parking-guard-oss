using System.Text.Json;
using Apg.Core;
using Apg.Core.Geometry;
using Apg.Edge.Api;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>Bảng zone: PUT thay toàn bộ vùng của một camera trong một giao dịch.</summary>
public sealed class ZoneStore(Database db, TimeProvider time)
{
    public IReadOnlyList<ZoneDto> ForCamera(string cameraId)
    {
        using var c = db.Open();
        return [.. c.Query<Row>("SELECT * FROM zone WHERE camera_id = @cameraId ORDER BY created_at, id", new { cameraId }).Select(r => r.ToDto())];
    }

    public IReadOnlyList<ZoneDto> Replace(string cameraId, IReadOnlyList<ZoneIn> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        // Vé đang trỏ tới ô sắp bị xóa thì bỏ liên kết (ticket.slot_id là khóa ngoại tới zone).
        var keep = zones.Where(z => !string.IsNullOrEmpty(z.Id)).Select(z => z.Id!).ToList();
        c.Execute("UPDATE ticket SET slot_id = NULL WHERE slot_id IN (SELECT id FROM zone WHERE camera_id = @cameraId) AND slot_id NOT IN @keep",
            new { cameraId, keep }, tx);
        c.Execute("DELETE FROM zone WHERE camera_id = @cameraId", new { cameraId }, tx);
        var now = Database.Iso(time.GetUtcNow());
        foreach (var z in zones)
        {
            c.Execute(
                """
                INSERT INTO zone (id, camera_id, kind, label, points_img, points_ground, out_direction, nvr_rule_id, depth_order, created_at, nvr_out_direction)
                VALUES (@Id, @cameraId, @Kind, @Label, @Points, NULL, @OutDirection, @NvrRuleId, @DepthOrder, @now, @NvrOutDirection)
                """,
                new
                {
                    Id = string.IsNullOrEmpty(z.Id) ? Ids.New("zone", time) : z.Id,
                    cameraId, z.Kind, z.Label, Points = JsonSerializer.Serialize(z.PointsImg), z.OutDirection, z.NvrRuleId, z.DepthOrder, now,
                    NvrOutDirection = z.NvrOutDirection is "a_to_b" or "b_to_a" or "both" ? z.NvrOutDirection : null,
                },
                tx);
        }

        tx.Commit();
        return ForCamera(cameraId);
    }

    /// <summary>Quy tắc cửa cho R8: mọi door_line có nvr_rule_id trên camera vai trò "door".</summary>
    public IReadOnlyList<Apg.Core.Parking.DoorRule> DoorRules()
    {
        using var c = db.Open();
        return [.. c.Query<(string CameraId, string RuleId, string? Dir)>(
                """
                SELECT z.camera_id, z.nvr_rule_id, z.nvr_out_direction FROM zone z JOIN camera cam ON cam.id = z.camera_id
                WHERE z.kind = 'door_line' AND z.nvr_rule_id IS NOT NULL AND cam.role = 'door'
                """)
            .Select(r => new Apg.Core.Parking.DoorRule(r.CameraId, r.RuleId, r.Dir switch
            {
                "a_to_b" => Apg.Core.Events.LineDirection.AToB,
                "b_to_a" => Apg.Core.Events.LineDirection.BToA,
                _ => Apg.Core.Events.LineDirection.Both,
            }))];
    }

    public IReadOnlyList<ZoneDto> Slots()
    {
        using var c = db.Open();
        return [.. c.Query<Row>("SELECT * FROM zone WHERE kind = 'slot' ORDER BY camera_id, depth_order, label").Select(r => r.ToDto())];
    }

    public static ZoneInput ToInput(ZoneIn z)
    {
        ArgumentNullException.ThrowIfNull(z);
        return new ZoneInput(z.Kind, z.Label, [.. z.PointsImg.Select(p => new Pt(p.Length > 0 ? p[0] : double.NaN, p.Length > 1 ? p[1] : double.NaN))],
            z.OutDirection, z.NvrRuleId, z.DepthOrder);
    }

    private sealed class Row
    {
        public string Id { get; set; } = "";
        public string CameraId { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? Label { get; set; }
        public string PointsImg { get; set; } = "[]";
        public string? PointsGround { get; set; }
        public string? OutDirection { get; set; }
        public string? NvrRuleId { get; set; }
        public long? DepthOrder { get; set; }

        public string? NvrOutDirection { get; set; }

        public ZoneDto ToDto() => new(Id, CameraId, Kind, Label,
            JsonSerializer.Deserialize<double[][]>(PointsImg) ?? [],
            PointsGround is null ? null : JsonSerializer.Deserialize<double[][]>(PointsGround),
            OutDirection, NvrRuleId, DepthOrder is { } d ? (int)d : null, NvrOutDirection);
    }
}
