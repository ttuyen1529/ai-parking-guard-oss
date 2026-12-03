using Apg.Core;
using Apg.Core.Alerts;
using Apg.Core.Events;
using Apg.Core.Rules;
using Apg.Edge.Api;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>nvr_event, incident, alert, alert_seen, media.</summary>
public sealed class EventStore(Database db, TimeProvider time)
{
    public void SaveNvrEvent(NvrEvent e, string? incidentId)
    {
        ArgumentNullException.ThrowIfNull(e);
        using var c = db.Open();
        c.Execute(
            """
            INSERT INTO nvr_event (id, device_id, channel, kind, state, target, rule_id, direction, ts_device, ts_received, incident_id)
            VALUES (@Id, @DeviceId, @Channel, @Kind, @State, @Target, @RuleId, @Direction, @TsDevice, @TsReceived, @IncidentId)
            """,
            new
            {
                Id = Ids.New("nev", time),
                e.DeviceId,
                e.Channel,
                Kind = SiteStore.Snake<NvrEventKind>(e.Kind),
                State = SiteStore.Snake<EventState>(e.State),
                Target = SiteStore.Snake<EventTarget>(e.Target),
                e.RuleId,
                Direction = SiteStore.Snake(e.Direction),
                TsDevice = Database.Iso(e.TsDevice),
                TsReceived = Database.Iso(e.TsReceived),
                IncidentId = incidentId,
            });
    }

    public void UpsertIncident(Incident i, bool shadow)
    {
        ArgumentNullException.ThrowIfNull(i);
        using var c = db.Open();
        c.Execute(
            """
            INSERT INTO incident (id, rule, camera_id, severity, opened_at, last_event_at, closed_at, event_count, shadow, rule_id, target, close_reason)
            VALUES (@Id, @Rule, @CameraId, @Severity, @OpenedAt, @LastEventAt, @ClosedAt, @EventCount, @Shadow, @RuleId, @Target, @CloseReason)
            ON CONFLICT(id) DO UPDATE SET severity = excluded.severity, last_event_at = excluded.last_event_at,
              closed_at = excluded.closed_at, event_count = excluded.event_count, target = excluded.target, close_reason = excluded.close_reason
            """,
            new
            {
                i.Id,
                i.Rule,
                i.CameraId,
                Severity = SiteStore.Snake<IncidentSeverity>(i.Severity),
                OpenedAt = Database.Iso(i.OpenedAt),
                LastEventAt = Database.Iso(i.LastEventAt),
                ClosedAt = Database.Iso(i.ClosedAt),
                i.EventCount,
                Shadow = shadow,
                i.RuleId,
                Target = SiteStore.Snake<EventTarget>(i.Target),
                CloseReason = SiteStore.Snake(i.CloseReason),
            });
    }

    public IReadOnlyList<IncidentDto> Incidents(DateTimeOffset? from, DateTimeOffset? to, int limit)
    {
        using var c = db.Open();
        return [.. c.Query<IncidentRow>(
            """
            SELECT id, rule, camera_id, severity, opened_at, last_event_at, closed_at, event_count, shadow, rule_id, target
            FROM incident WHERE (@from IS NULL OR opened_at >= @from) AND (@to IS NULL OR opened_at < @to)
            ORDER BY opened_at DESC LIMIT @limit
            """,
            new { from = Database.Iso(from), to = Database.Iso(to), limit }).Select(r => r.ToDto())];
    }

    public IncidentDto? Incident(string id)
    {
        using var c = db.Open();
        return c.QuerySingleOrDefault<IncidentRow>(
            "SELECT id, rule, camera_id, severity, opened_at, last_event_at, closed_at, event_count, shadow, rule_id, target FROM incident WHERE id = @id",
            new { id })?.ToDto();
    }

    public void UpsertAlert(Alert a, string? note = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        using var c = db.Open();
        c.Execute(
            """
            INSERT INTO alert (id, source_type, source_id, level, code, title, status, delivered, created_at, updated_at,
              acknowledged_at, acknowledged_by, resolved_at, resolved_by, resolution, note, camera_id, shadow, reminders)
            VALUES (@Id, @SourceType, @SourceId, @Level, @Code, @Title, @Status, @Delivered, @CreatedAt, @UpdatedAt,
              @AcknowledgedAt, @AcknowledgedBy, @ResolvedAt, @ResolvedBy, @Resolution, @Note, @CameraId, @Shadow, @Reminders)
            ON CONFLICT(id) DO UPDATE SET level = excluded.level, title = excluded.title, status = excluded.status,
              updated_at = excluded.updated_at, acknowledged_at = excluded.acknowledged_at,
              acknowledged_by = COALESCE(excluded.acknowledged_by, alert.acknowledged_by),
              resolved_at = excluded.resolved_at, resolved_by = excluded.resolved_by, resolution = excluded.resolution,
              note = COALESCE(excluded.note, alert.note), reminders = excluded.reminders
            """,
            new
            {
                a.Id,
                SourceType = SiteStore.Snake<AlertSourceType>(a.SourceType),
                a.SourceId,
                Level = SiteStore.Snake<AlertLevel>(a.Level),
                a.Code,
                a.Title,
                Status = SiteStore.Snake<AlertStatus>(a.Status),
                a.Delivered,
                CreatedAt = Database.Iso(a.CreatedAt),
                UpdatedAt = Database.Iso(a.UpdatedAt),
                AcknowledgedAt = Database.Iso(a.AcknowledgedAt),
                AcknowledgedBy = (string?)null,
                ResolvedAt = Database.Iso(a.ResolvedAt),
                a.ResolvedBy,
                Resolution = SiteStore.Snake(a.Resolution),
                Note = note,
                a.CameraId,
                a.Shadow,
                a.Reminders,
            });
    }

    public void SetAcknowledgedBy(string alertId, string? by)
    {
        using var c = db.Open();
        c.Execute("UPDATE alert SET acknowledged_by = COALESCE(acknowledged_by, @by) WHERE id = @alertId", new { alertId, by });
    }

    public sealed class AlertRow
    {
        public string Id { get; set; } = "";
        public string SourceType { get; set; } = "";
        public string? SourceId { get; set; }
        public string Level { get; set; } = "";
        public string Code { get; set; } = "";
        public string Title { get; set; } = "";
        public string Status { get; set; } = "";
        public bool Shadow { get; set; }
        public string? CameraId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public DateTimeOffset? FirstOutwardAt { get; set; }
        public DateTimeOffset? AcknowledgedAt { get; set; }
        public string? AcknowledgedBy { get; set; }
        public DateTimeOffset? ResolvedAt { get; set; }
        public string? ResolvedBy { get; set; }
        public string? Resolution { get; set; }
        public string? Note { get; set; }
        public int Reminders { get; set; }

        public Alert ToCore() => new(
            Id, Enum.Parse<AlertSourceType>(SourceType, true), SourceId, Enum.Parse<AlertLevel>(Level, true), Code, Title,
            ParseStatus(Status), Shadow, CameraId, CreatedAt, UpdatedAt, AcknowledgedAt, ResolvedAt,
            Resolution is null ? null : ParseResolution(Resolution), ResolvedBy, Reminders);

        private static AlertStatus ParseStatus(string s) => Enum.Parse<AlertStatus>(s, true);

        private static Resolution ParseResolution(string s) => Enum.Parse<Resolution>(s.Replace("_", "", StringComparison.Ordinal), true);
    }

    public sealed record AlertQuery(string? Status, string? Level, DateTimeOffset? From, DateTimeOffset? To, string? CameraId, bool? Shadow, string? Cursor, int Limit);

    public (IReadOnlyList<AlertRow> Items, string? Next) Alerts(AlertQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        using var c = db.Open();
        // Con trỏ = id cuối trang (ULID tăng theo thời gian), sắp xếp mới nhất trước.
        var rows = c.Query<AlertRow>(
            """
            SELECT * FROM alert
            WHERE (@Status IS NULL OR status = @Status) AND (@Level IS NULL OR level = @Level)
              AND (@From IS NULL OR created_at >= @From) AND (@To IS NULL OR created_at < @To)
              AND (@CameraId IS NULL OR camera_id = @CameraId) AND (@Shadow IS NULL OR shadow = @Shadow)
              AND (@Cursor IS NULL OR id < @Cursor)
            ORDER BY id DESC LIMIT @Take
            """,
            new { q.Status, q.Level, From = Database.Iso(q.From), To = Database.Iso(q.To), q.CameraId, q.Shadow, q.Cursor, Take = q.Limit + 1 }).ToList();
        var next = rows.Count > q.Limit ? rows[q.Limit - 1].Id : null;
        return (rows.Take(q.Limit).ToList(), next);
    }

    public AlertRow? Alert(string id)
    {
        using var c = db.Open();
        return c.QuerySingleOrDefault<AlertRow>("SELECT * FROM alert WHERE id = @id", new { id });
    }

    public IReadOnlyList<Alert> OpenAlerts()
    {
        using var c = db.Open();
        return [.. c.Query<AlertRow>("SELECT * FROM alert WHERE status != 'resolved' ORDER BY created_at DESC").Select(r => r.ToCore())];
    }

    /// <summary>Ghi lần đầu một màn hình hiện thẻ. Gọi lặp từ cùng thiết bị thì bỏ qua.</summary>
    public void Seen(string alertId, string clientId, DateTimeOffset shownAt)
    {
        using var c = db.Open();
        var now = Database.Iso(time.GetUtcNow());
        c.Execute("INSERT OR IGNORE INTO alert_seen (alert_id, client_id, shown_at, received_at) VALUES (@alertId, @clientId, @shown, @now)",
            new { alertId, clientId, shown = Database.Iso(shownAt), now });
        c.Execute("UPDATE alert SET first_seen_at = COALESCE(first_seen_at, @shown) WHERE id = @alertId", new { alertId, shown = Database.Iso(shownAt) });
    }

    public void AddMedia(string id, string kind, string ownerType, string ownerId, string path, string mime, long bytes, DateTimeOffset expires)
    {
        using var c = db.Open();
        c.Execute(
            """
            INSERT INTO media (id, kind, owner_type, owner_id, path, mime, bytes, encrypted, created_at, expires_at)
            VALUES (@id, @kind, @ownerType, @ownerId, @path, @mime, @bytes, 1, @now, @expires)
            """,
            new { id, kind, ownerType, ownerId, path, mime, bytes, now = Database.Iso(time.GetUtcNow()), expires = Database.Iso(expires) });
    }

    public sealed class MediaRow
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? OwnerType { get; set; }
        public string? OwnerId { get; set; }
        public string Path { get; set; } = "";
        public string Mime { get; set; } = "";
        public long Bytes { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
    }

    private sealed class IncidentRow
    {
        public string Id { get; set; } = "";
        public string Rule { get; set; } = "";
        public string CameraId { get; set; } = "";
        public string Severity { get; set; } = "";
        public DateTimeOffset OpenedAt { get; set; }
        public DateTimeOffset LastEventAt { get; set; }
        public DateTimeOffset? ClosedAt { get; set; }
        public int EventCount { get; set; }
        public bool Shadow { get; set; }
        public string? RuleId { get; set; }
        public string Target { get; set; } = "unknown";

        public IncidentDto ToDto() => new(Id, Rule, CameraId, Severity, OpenedAt, LastEventAt, ClosedAt, EventCount, Shadow, RuleId, Target);
    }

    public IReadOnlyList<MediaRow> MediaFor(string ownerType, string ownerId)
    {
        using var c = db.Open();
        return [.. c.Query<MediaRow>(
            "SELECT id, kind, owner_type, owner_id, path, mime, bytes, expires_at FROM media WHERE owner_type = @ownerType AND owner_id = @ownerId ORDER BY created_at",
            new { ownerType, ownerId })];
    }

    public MediaRow? Media(string id)
    {
        using var c = db.Open();
        return c.QuerySingleOrDefault<MediaRow>("SELECT id, kind, owner_type, owner_id, path, mime, bytes, expires_at FROM media WHERE id = @id", new { id });
    }

    /// <summary>Media hết hạn (không bị ghim) và xóa dòng; trả đường dẫn file để xóa trước (06 mục 6.3).</summary>
    public IReadOnlyList<MediaRow> ExpiredMedia(DateTimeOffset now)
    {
        using var c = db.Open();
        return [.. c.Query<MediaRow>(
            "SELECT id, kind, owner_type, owner_id, path, mime, bytes, expires_at FROM media WHERE expires_at < @now AND (pinned_until IS NULL OR pinned_until < @now)",
            new { now = Database.Iso(now) })];
    }

    /// <summary>Ghim media của một chủ sở hữu tới <paramref name="until"/> (cảnh báo đã xác nhận: giữ quá hạn lưu trữ, tối đa 30 ngày).</summary>
    public int PinMedia(string ownerType, string ownerId, DateTimeOffset until)
    {
        using var c = db.Open();
        return c.Execute("UPDATE media SET pinned_until = @until WHERE owner_type = @ownerType AND owner_id = @ownerId AND (pinned_until IS NULL OR pinned_until < @until)",
            new { ownerType, ownerId, until = Database.Iso(until.ToUniversalTime()) });
    }

    public bool IsPinned(string id, DateTimeOffset now)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM media WHERE id = @id AND pinned_until >= @now", new { id, now = Database.Iso(now.ToUniversalTime()) }) > 0;
    }

    public void DeleteMedia(string id)
    {
        using var c = db.Open();
        c.Execute("DELETE FROM media WHERE id = @id", new { id });
    }

    /// <summary>Media tạo trong [from, to), lọc theo camera nếu có (ảnh của camera và của sự cố thuộc camera đó).</summary>
    public IReadOnlyList<MediaRow> MediaInRange(DateTimeOffset from, DateTimeOffset to, string? cameraId)
    {
        using var c = db.Open();
        return [.. c.Query<MediaRow>(
            """
            SELECT id, kind, owner_type, owner_id, path, mime, bytes, expires_at FROM media
            WHERE created_at >= @from AND created_at < @to
              AND (@cameraId IS NULL
                   OR (owner_type = 'camera' AND owner_id = @cameraId)
                   OR (owner_type = 'incident' AND owner_id IN (SELECT id FROM incident WHERE camera_id = @cameraId)))
            """,
            new { from = Database.Iso(from), to = Database.Iso(to), cameraId })];
    }

    public void PurgeOldEvents(DateTimeOffset now)
    {
        using var c = db.Open();
        c.Execute("DELETE FROM nvr_event WHERE ts_received < @t", new { t = Database.Iso(now.AddDays(-7)) });
    }

    public IReadOnlyList<DailyMetrics> Daily(DateOnly from, DateOnly to, TimeZoneInfo zone)
    {
        using var c = db.Open();
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), zone.BaseUtcOffset);
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), zone.BaseUtcOffset);
        var rows = c.Query<(string CreatedAt, string Level, string? Resolution)>(
            "SELECT created_at, level, resolution FROM alert WHERE created_at >= @s AND created_at < @e AND source_type != 'system'",
            new { s = Database.Iso(start), e = Database.Iso(end) }).ToList();
        var result = new List<DailyMetrics>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var day = rows.Where(r => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(r.CreatedAt, System.Globalization.CultureInfo.InvariantCulture), zone).DateTime) == d).ToList();
            result.Add(new DailyMetrics(
                d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                Departures: 0,
                Alerts: day.Count(r => r.Level is "alert" or "critical"),
                Notices: day.Count(r => string.Equals(r.Level, "notice", StringComparison.Ordinal)),
                FalseAlerts: day.Count(r => string.Equals(r.Resolution, "false_detection", StringComparison.Ordinal)),
                LatencyP95Ms: null,
                CoverageMinutesLost: 0));
        }

        return result;
    }
}
