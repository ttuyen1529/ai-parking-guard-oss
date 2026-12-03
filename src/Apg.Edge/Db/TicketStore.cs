using System.Text.Json;
using Apg.Core.Parking;
using Apg.Edge.Api;
using Apg.Edge.Json;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>Bảng ticket, departure, door_exit (MVP-1). apg-vision ghi vào qua engine; API chỉ đọc.</summary>
public sealed class TicketStore(Database db, TimeProvider time, Media.MediaService media)
{
    public void UpsertTicket(Ticket t)
    {
        ArgumentNullException.ThrowIfNull(t);
        using var c = db.Open();
        c.Execute(
            """
            INSERT INTO ticket (id, camera_id, slot_id, display_no, state, owner_status, opened_at, closed_at, close_reason, position_ground)
            VALUES (@Id, @CameraId, @SlotId, @DisplayNo, @State, @Owner, @OpenedAt, @ClosedAt, @CloseReason, @Pos)
            ON CONFLICT(id) DO UPDATE SET slot_id = excluded.slot_id, state = excluded.state, owner_status = excluded.owner_status,
              closed_at = excluded.closed_at, close_reason = excluded.close_reason, position_ground = excluded.position_ground
            """,
            new
            {
                t.Id,
                t.CameraId,
                t.SlotId,
                t.DisplayNo,
                State = EnumText.Snake(t.State),
                Owner = t.OwnerKnown ? "known" : "unknown",
                OpenedAt = Database.Iso(t.OpenedAt),
                ClosedAt = Database.Iso(t.ClosedAt),
                CloseReason = t.CloseReason is { } r ? EnumText.Snake(r) : null,
                Pos = JsonSerializer.Serialize(new[] { t.Position.X, t.Position.Y }),
            });
    }

    public void SaveDeparture(string id, Departure d, string ticketId, DepartureFeatures f, DepartureScore s, bool shadow, string? lighting = null)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(s);
        using var c = db.Open();
        c.Execute(
            """
            INSERT INTO departure (id, ticket_id, t_first_out, t_crossed, features, score, score_breakdown, decision, shadow, lighting)
            VALUES (@id, @ticketId, @firstOut, @crossed, @features, @score, @breakdown, @decision, @shadow, @lighting)
            """,
            new
            {
                id,
                ticketId,
                firstOut = Database.Iso(d.FirstOutAt.ToUniversalTime()),
                crossed = Database.Iso(d.CrossedAt.ToUniversalTime()),
                lighting,
                features = JsonSerializer.Serialize(f, ApiJson.Options),
                score = s.Score,
                breakdown = JsonSerializer.Serialize(s.Reasons, ApiJson.Options),
                decision = EnumText.Snake(s.Decision),
                shadow,
            });
    }

    /// <summary>Đóng vé còn mở của camera (apg-vision khởi động lại không còn theo dõi chúng). Trả số vé đã đóng.</summary>
    public int CloseOpenTickets(string cameraId, DateTimeOffset now)
    {
        using var c = db.Open();
        return c.Execute("UPDATE ticket SET state = 'closed', closed_at = @t, close_reason = 'manual' WHERE camera_id = @cameraId AND state <> 'closed'",
            new { cameraId, t = Database.Iso(now.ToUniversalTime()) });
    }

    /// <summary>Số phiếu tiếp theo trong ngày làm việc hiện tại (đổi lúc 04:00 giờ quán) của camera, để không trùng sau khi khởi động lại.</summary>
    public int NextDisplayNo(string cameraId, DateTimeOffset now)
    {
        var zone = Apg.Core.Schedule.ShopSchedule.VietnamTime;
        var (from, to) = ReviewStore.DayWindow(ReviewStore.ShopDay(now, zone), zone);
        using var c = db.Open();
        var opened = c.Query<(string OpenedAt, long No)>("SELECT opened_at, display_no FROM ticket WHERE camera_id = @cameraId", new { cameraId })
            .Where(r => DateTimeOffset.Parse(r.OpenedAt, System.Globalization.CultureInfo.InvariantCulture) is var t && t >= from && t < to)
            .OrderByDescending(r => DateTimeOffset.Parse(r.OpenedAt, System.Globalization.CultureInfo.InvariantCulture))
            .FirstOrDefault();
        return opened.OpenedAt is null ? 1 : (int)(opened.No % 999) + 1;
    }

    public void SetDepartureClip(string departureId, string mediaId)
    {
        using var c = db.Open();
        c.Execute("UPDATE departure SET clip_media_id = @mediaId WHERE id = @departureId", new { departureId, mediaId });
    }

    public void SaveDoorExit(DoorExit e)
    {
        ArgumentNullException.ThrowIfNull(e);
        using var c = db.Open();
        c.Execute(
            "INSERT OR REPLACE INTO door_exit (id, camera_id, ts, source, consumed_by) VALUES (@Id, @CameraId, @Ts, @Source, @ConsumedBy)",
            new { e.Id, e.CameraId, Ts = Database.Iso(e.Ts), e.Source, e.ConsumedBy });
    }

    public int DoorExitsSince(DateTimeOffset since)
    {
        using var c = db.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM door_exit WHERE ts >= @since", new { since = Database.Iso(since) });
    }

    public IReadOnlyList<TicketDto> Tickets(string? state, DateTimeOffset? from, DateTimeOffset? to)
    {
        using var c = db.Open();
        return [.. c.Query<Row>(
            """
            SELECT t.*, z.label AS slot_label FROM ticket t LEFT JOIN zone z ON z.id = t.slot_id
            WHERE (@state IS NULL OR t.state = @state) AND (@from IS NULL OR t.opened_at >= @from) AND (@to IS NULL OR t.opened_at < @to)
            ORDER BY t.opened_at DESC LIMIT 500
            """,
            new { state, from = Database.Iso(from), to = Database.Iso(to) }).Select(ToDto)];
    }

    public IReadOnlyList<TicketDto> OpenTickets() =>
        [.. Tickets(null, null, null).Where(t => !string.Equals(t.State, "closed", StringComparison.Ordinal))];

    public TicketDetailDto? Ticket(string id)
    {
        using var c = db.Open();
        var t = c.QuerySingleOrDefault<Row>("SELECT t.*, z.label AS slot_label FROM ticket t LEFT JOIN zone z ON z.id = t.slot_id WHERE t.id = @id", new { id });
        if (t is null)
        {
            return null;
        }

        var d = c.QuerySingleOrDefault<(string Id, string TicketId, string TFirstOut, string TCrossed, double Score, string Decision, bool Shadow, string Breakdown, long? LatencyMs)?>(
            "SELECT id, ticket_id, t_first_out, t_crossed, score, decision, shadow, score_breakdown, latency_ms FROM departure WHERE ticket_id = @id ORDER BY t_crossed DESC LIMIT 1",
            new { id });
        DepartureDto? dep = d is { } x
            ? new DepartureDto(x.Id, x.TicketId, Parse(x.TFirstOut), Parse(x.TCrossed), x.Score, x.Decision, x.Shadow,
                JsonSerializer.Deserialize<List<ScoreItem>>(x.Breakdown, ApiJson.Options) ?? [], x.LatencyMs)
            : null;
        return new TicketDetailDto(ToDto(t), dep);
    }

    private TicketDto ToDto(Row r)
    {
        var end = r.ClosedAt ?? time.GetUtcNow();
        return new TicketDto(r.Id, (int)r.DisplayNo, r.CameraId, r.SlotId, r.SlotLabel, r.State, r.OwnerStatus, r.OpenedAt, r.ClosedAt,
            r.CloseReason, Image(r.Id, "crop_vehicle"), Image(r.Id, "crop_person"), (int)Math.Max(0, (end - r.OpenedAt).TotalMinutes));
    }

    /// <summary>Ảnh xe / người đến lúc mở phiếu (apg-vision gửi, TUY-124), URL ký 15 phút.</summary>
    private MediaRef? Image(string ticketId, string kind) =>
        media.RefsFor("ticket", ticketId).FirstOrDefault(m => string.Equals(m.Kind, kind, StringComparison.Ordinal));

    /// <summary>Ghi id media ảnh lúc mở phiếu vào ticket (vehicle_media_id / owner_media_id).</summary>
    public void SetTicketImage(string ticketId, string kind, string mediaId)
    {
        using var c = db.Open();
        c.Execute(kind is "crop_vehicle"
            ? "UPDATE ticket SET vehicle_media_id = @mediaId WHERE id = @ticketId"
            : "UPDATE ticket SET owner_media_id = @mediaId WHERE id = @ticketId", new { ticketId, mediaId });
    }

    /// <summary>Thông tin lượt rời cho thẻ cảnh báo: phiếu, lúc bắt đầu ra, điểm và lý do.</summary>
    public (string TicketId, DateTimeOffset FirstOut, double Score, IReadOnlyList<ScoreItem> Reasons)? DepartureInfo(string departureId)
    {
        using var c = db.Open();
        var d = c.QuerySingleOrDefault<(string TicketId, string TFirstOut, double Score, string Breakdown)?>(
            "SELECT ticket_id, t_first_out, score, score_breakdown FROM departure WHERE id = @departureId", new { departureId });
        return d is { } x
            ? (x.TicketId, Parse(x.TFirstOut), x.Score, JsonSerializer.Deserialize<List<ScoreItem>>(x.Breakdown, ApiJson.Options) ?? [])
            : null;
    }

    private static DateTimeOffset Parse(string s) => DateTimeOffset.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private sealed class Row
    {
        public string Id { get; set; } = "";
        public string CameraId { get; set; } = "";
        public string? SlotId { get; set; }
        public string? SlotLabel { get; set; }
        public long DisplayNo { get; set; }
        public string State { get; set; } = "";
        public string OwnerStatus { get; set; } = "";
        public DateTimeOffset OpenedAt { get; set; }
        public DateTimeOffset? ClosedAt { get; set; }
        public string? CloseReason { get; set; }
    }
}
