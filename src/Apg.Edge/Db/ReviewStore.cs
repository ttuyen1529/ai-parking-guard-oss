using System.Globalization;
using Apg.Core;
using Apg.Core.Parking;
using Apg.Core.Schedule;
using Apg.Core.Shadow;
using Apg.Edge.Api;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>
/// Shadow mode (TUY-126, docs/tech/08 mục 8.4): lấy mẫu lượt rời mỗi ngày để đo cả báo giả lẫn bỏ sót, hàng đợi gán nhãn,
/// giờ dàn dựng, và gom dữ liệu cho <see cref="ShadowMetrics"/>.
/// </summary>
public sealed class ReviewStore(Database db, TimeProvider time)
{
    /// <summary>Lấy 10% lượt rời silent, tối thiểu 10 mỗi ngày (hoặc tất cả nếu ít hơn).</summary>
    public const double SilentRate = 0.10;

    public const int SilentMin = 10;

    /// <summary>Ngày của quán đổi lúc 04:00 giờ quán, như số phiếu xe (06 mục ticket.display_no).</summary>
    public static readonly TimeSpan DayStart = TimeSpan.FromHours(4);

    public static (DateTimeOffset From, DateTimeOffset To) DayWindow(DateOnly day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = day.ToDateTime(TimeOnly.MinValue) + DayStart;
        var from = new DateTimeOffset(local, zone.GetUtcOffset(local));
        return (from, from.AddDays(1));
    }

    public static DateOnly ShopDay(DateTimeOffset t, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return DateOnly.FromDateTime((TimeZoneInfo.ConvertTime(t, zone) - DayStart).DateTime);
    }

    /// <summary>
    /// Lấy mẫu một ngày của quán: 100% lượt rời không silent (alerted), 100% lượt rời trong giờ dàn dựng (staged),
    /// 10% lượt rời silent (random_unalerted, trọng số = số silent / số lấy), 100% vé lost không có lượt rời (lost_ticket).
    /// Chạy lại được: mẫu đã có giữ nguyên; phần ngẫu nhiên chỉ lấy một lần mỗi ngày.
    /// </summary>
    public SampleDayResult SampleDay(DateOnly day, TimeZoneInfo zone, Random? random = null)
    {
        var rnd = random ?? Random.Shared;
        var (from, to) = DayWindow(day, zone);
        var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var now = Database.Iso(time.GetUtcNow());
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var deps = c.Query<(string Id, string TicketId, string Crossed, string Decision, string CameraId)>(
            """
            SELECT d.id, d.ticket_id, d.t_crossed, d.decision, t.camera_id FROM departure d JOIN ticket t ON t.id = d.ticket_id
            WHERE d.t_crossed >= @from AND d.t_crossed < @to
            """, new { from = U(from), to = U(to) }, tx).ToList();
        var staged = c.Query<(string? CameraId, string FromTs, string ToTs)>(
            "SELECT camera_id, from_ts, to_ts FROM staged_window WHERE to_ts > @from AND from_ts < @to",
            new { from = U(from), to = U(to) }, tx).ToList();
        var already = c.Query<string>("SELECT departure_id FROM review_sample WHERE day = @dayText AND departure_id IS NOT NULL", new { dayText }, tx).ToHashSet(StringComparer.Ordinal);
        var randomDone = c.ExecuteScalar<long>("SELECT COUNT(*) FROM review_sample WHERE day = @dayText AND reason = 'random_unalerted'", new { dayText }, tx) > 0;

        bool InStaged((string Id, string TicketId, string Crossed, string Decision, string CameraId) d)
        {
            var t = Parse(d.Crossed);
            return staged.Exists(s => (s.CameraId is null || string.Equals(s.CameraId, d.CameraId, StringComparison.Ordinal)) && t >= Parse(s.FromTs) && t <= Parse(s.ToTs));
        }

        int alerted = 0, stagedN = 0, randomN = 0, lost = 0;
        void Insert(string? depId, string? ticketId, string reason, double weight) =>
            c.Execute(
                "INSERT INTO review_sample (id, departure_id, ticket_id, reason, weight, day, created_at) VALUES (@id, @depId, @ticketId, @reason, @weight, @dayText, @now)",
                new { id = Ids.New("rvw", time), depId, ticketId, reason, weight, dayText, now }, tx);

        var silent = new List<(string Id, string TicketId)>();
        foreach (var d in deps.Where(d => !already.Contains(d.Id)))
        {
            if (InStaged(d))
            {
                Insert(d.Id, d.TicketId, "staged", 1);
                stagedN++;
            }
            else if (d.Decision is not "silent")
            {
                Insert(d.Id, d.TicketId, "alerted", 1);
                alerted++;
            }
            else
            {
                silent.Add((d.Id, d.TicketId));
            }
        }

        var silentTotal = deps.Count(d => d.Decision is "silent" && !InStaged(d));
        if (!randomDone && silent.Count > 0)
        {
            var take = Math.Min(silent.Count, Math.Max(SilentMin, (int)Math.Ceiling(silentTotal * SilentRate)));
            var weight = silentTotal / (double)take;
            foreach (var s in silent.OrderBy(_ => rnd.Next()).Take(take))
            {
                Insert(s.Id, s.TicketId, "random_unalerted", weight);
                randomN++;
            }
        }

        // Vé lost không gắn lượt rời nào: hoặc xe đi mà hệ thống không thấy (bỏ sót), hoặc track lỗi.
        var lostTickets = c.Query<string>(
            """
            SELECT t.id FROM ticket t
            WHERE (t.state = 'lost' OR t.close_reason = 'lost_timeout')
              AND COALESCE(t.closed_at, t.opened_at) >= @from AND COALESCE(t.closed_at, t.opened_at) < @to
              AND NOT EXISTS (SELECT 1 FROM departure d WHERE d.ticket_id = t.id)
              AND NOT EXISTS (SELECT 1 FROM review_sample r WHERE r.ticket_id = t.id AND r.departure_id IS NULL)
            """, new { from = U(from), to = U(to) }, tx).ToList();
        foreach (var t in lostTickets)
        {
            Insert(null, t, "lost_ticket", 1);
            lost++;
        }

        // Lượt rời silent không được lấy mẫu: không ai xem clip của chúng, xóa sớm thay vì chờ hết hạn (TUY-127).
        var sampled = c.Query<string>("SELECT departure_id FROM review_sample WHERE day = @dayText AND departure_id IS NOT NULL", new { dayText }, tx)
            .ToHashSet(StringComparer.Ordinal);
        var unsampled = deps.Where(d => d.Decision is "silent" && !sampled.Contains(d.Id)).Select(d => d.Id).ToList();
        tx.Commit();
        return new SampleDayResult(dayText, deps.Count, alerted, stagedN, silentTotal, randomN, lost) { UnsampledSilent = unsampled };
    }

    /// <summary>Lấy mẫu các ngày đã qua chưa lấy (gọi định kỳ từ GuardEngine), tối đa 14 ngày trở lại.</summary>
    public IReadOnlyList<SampleDayResult> SamplePendingDays(TimeZoneInfo zone)
    {
        var today = ShopDay(time.GetUtcNow(), zone);
        using (var c = db.Open())
        {
            var last = c.ExecuteScalar<string?>("SELECT value FROM setting WHERE key = 'review_sampled_until'");
            var start = last is null ? today.AddDays(-1) : DateOnly.ParseExact(last, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(1);
            if (start < today.AddDays(-14))
            {
                start = today.AddDays(-14);
            }

            var results = new List<SampleDayResult>();
            for (var d = start; d < today; d = d.AddDays(1))
            {
                results.Add(SampleDay(d, zone));
                c.Execute("INSERT INTO setting (key, value) VALUES ('review_sampled_until', @v) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                    new { v = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
            }

            return results;
        }
    }

    public IReadOnlyList<ReviewSampleDto> Queue(bool unlabeledOnly, string? day, int limit)
    {
        using var c = db.Open();
        return [.. c.Query<SampleRow>(
            $"""
            {SampleSelect}
            WHERE (@unlabeledOnly = 0 OR r.label IS NULL) AND (@day IS NULL OR r.day = @day)
            ORDER BY r.label IS NOT NULL, CASE r.reason WHEN 'staged' THEN 0 WHEN 'alerted' THEN 1 WHEN 'lost_ticket' THEN 2 ELSE 3 END, r.id
            LIMIT @limit
            """, new { unlabeledOnly = unlabeledOnly ? 1 : 0, day, limit }).Select(ToDto)];
    }

    public ReviewSampleDto? Sample(string id)
    {
        using var c = db.Open();
        return c.Query<SampleRow>($"{SampleSelect} WHERE r.id = @id", new { id }).Select(ToDto).FirstOrDefault();
    }

    /// <summary>Gán nhãn. Mẫu vé lost chỉ nhận departed | not_departure | unclear; mẫu lượt rời không nhận departed.</summary>
    public ReviewSampleDto? Label(string id, string label, string reviewer, string? notes)
    {
        var s = Sample(id) ?? throw new KeyNotFoundException(id);
        if (!ReviewLabels.All.Contains(label))
        {
            throw new ArgumentException($"Nhãn không hợp lệ: {label}. Dùng: {string.Join(", ", ReviewLabels.All)}", nameof(label));
        }

        var isLost = s.DepartureId is null;
        if (isLost && label is not (ReviewLabels.Departed or ReviewLabels.NotDeparture or ReviewLabels.Unclear))
        {
            throw new ArgumentException("Mẫu vé lost chỉ gán departed, not_departure hoặc unclear.", nameof(label));
        }

        if (!isLost && label is ReviewLabels.Departed)
        {
            throw new ArgumentException("Nhãn departed chỉ dùng cho mẫu vé lost.", nameof(label));
        }

        using var c = db.Open();
        c.Execute("UPDATE review_sample SET label = @label, reviewer = @reviewer, reviewed_at = @t, notes = @notes WHERE id = @id",
            new { id, label, reviewer, notes, t = Database.Iso(time.GetUtcNow()) });
        return Sample(id);
    }

    /// <summary>
    /// Phản hồi của nhân viên trên thẻ cảnh báo lượt rời (TUY-124) thành nhãn shadow mode: chủ/người quen/nhân viên/bình thường
    /// → legit, báo nhầm → not_departure, mất xe → theft; "đã kiểm tra" và "không rõ" không gán. Không ghi đè nhãn đã có
    /// (đội pilot gán qua /review/queue thắng). Chưa có mẫu thì tạo (reason alerted, hoặc staged nếu trong giờ dàn dựng).
    /// </summary>
    public string? LabelFromCounter(string departureId, Apg.Core.Alerts.Resolution resolution, string reviewer)
    {
        var label = resolution switch
        {
            Apg.Core.Alerts.Resolution.Owner or Apg.Core.Alerts.Resolution.Acquaintance or Apg.Core.Alerts.Resolution.Staff or Apg.Core.Alerts.Resolution.Normal => ReviewLabels.Legit,
            Apg.Core.Alerts.Resolution.FalseDetection => ReviewLabels.NotDeparture,
            Apg.Core.Alerts.Resolution.Theft => ReviewLabels.Theft,
            _ => null,
        };
        if (label is null)
        {
            return null;
        }

        using var c = db.Open();
        var dep = c.QuerySingleOrDefault<(string TicketId, string Crossed, string CameraId)?>(
            "SELECT d.ticket_id, d.t_crossed, t.camera_id FROM departure d JOIN ticket t ON t.id = d.ticket_id WHERE d.id = @departureId", new { departureId });
        if (dep is not { } d)
        {
            return null;
        }

        var now = Database.Iso(time.GetUtcNow());
        var existing = c.QuerySingleOrDefault<(string Id, string? Label)?>("SELECT id, label FROM review_sample WHERE departure_id = @departureId", new { departureId });
        if (existing is { } e)
        {
            c.Execute("UPDATE review_sample SET label = @label, reviewer = @reviewer, reviewed_at = @now, notes = 'quầy' WHERE id = @id AND label IS NULL",
                new { e.Id, label, reviewer, now });
            return e.Id;
        }

        var staged = c.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM staged_window WHERE from_ts <= @t AND to_ts >= @t AND (camera_id IS NULL OR camera_id = @cam)",
            new { t = d.Crossed, cam = d.CameraId }) > 0;
        var id = Ids.New("rvw", time);
        var day = ShopDay(Parse(d.Crossed), ShopSchedule.VietnamTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        c.Execute(
            """
            INSERT INTO review_sample (id, departure_id, ticket_id, reason, weight, day, created_at, label, reviewer, reviewed_at, notes)
            VALUES (@id, @departureId, @ticketId, @reason, 1, @day, @now, @label, @reviewer, @now, 'quầy')
            """, new { id, departureId, ticketId = d.TicketId, reason = staged ? "staged" : "alerted", day, now, label, reviewer });
        return id;
    }

    public StagedWindowDto AddStaged(DateTimeOffset from, DateTimeOffset to, string? cameraId, string? note, string createdBy)
    {
        if (to <= from)
        {
            throw new ArgumentException("to phải sau from.", nameof(to));
        }

        var dto = new StagedWindowDto(Ids.New("stg", time), cameraId, from, to, note, createdBy, time.GetUtcNow());
        using var c = db.Open();
        c.Execute("INSERT INTO staged_window (id, camera_id, from_ts, to_ts, note, created_by, created_at) VALUES (@Id, @CameraId, @f, @t, @Note, @CreatedBy, @c)",
            new { dto.Id, dto.CameraId, f = U(from), t = U(to), dto.Note, dto.CreatedBy, c = Database.Iso(dto.CreatedAt) });
        return dto;
    }

    public IReadOnlyList<StagedWindowDto> Staged()
    {
        using var c = db.Open();
        return [.. c.Query<(string Id, string? CameraId, string FromTs, string ToTs, string? Note, string? CreatedBy, string CreatedAt)>(
                "SELECT id, camera_id, from_ts, to_ts, note, created_by, created_at FROM staged_window ORDER BY from_ts DESC")
            .Select(r => new StagedWindowDto(r.Id, r.CameraId, Parse(r.FromTs), Parse(r.ToTs), r.Note, r.CreatedBy ?? "", Parse(r.CreatedAt)))];
    }

    /// <summary>Gom dữ liệu [from, to) cho <see cref="ShadowMetrics.Build"/>: mẫu, số ngày mở cửa, thời gian giám sát thực, R0 mỗi đêm.</summary>
    public (IReadOnlyList<ReviewItem> Items, SiteContext Context) MetricsInput(string site, DateTimeOffset from, DateTimeOffset to, ShopSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        using var c = db.Open();
        var rows = c.Query<(string Reason, string? Label, double Weight, string? Decision, string? Crossed, string? Lighting, long? LatencyMs, string? TicketAt)>(
            """
            SELECT r.reason, r.label, r.weight, d.decision, d.t_crossed, d.lighting, d.latency_ms, COALESCE(t.closed_at, t.opened_at)
            FROM review_sample r LEFT JOIN departure d ON d.id = r.departure_id LEFT JOIN ticket t ON t.id = r.ticket_id
            WHERE COALESCE(d.t_crossed, t.closed_at, t.opened_at) >= @from AND COALESCE(d.t_crossed, t.closed_at, t.opened_at) < @to
            """, new { from = U(from), to = U(to) }).ToList();
        var items = rows.Select(r =>
        {
            var at = Parse(r.Crossed ?? r.TicketAt!);
            DepartureDecision? dec = r.Decision is null ? null : Enum.Parse<DepartureDecision>(r.Decision, ignoreCase: true);
            return new ReviewItem(site, r.Lighting ?? "day", at, r.Reason, dec, r.Label, r.Weight, schedule.IsOpen(at), r.LatencyMs / 1000.0);
        }).ToList();

        // Ngày mở cửa đã qua trong khoảng (xét từng giờ), và số sự cố R0 mỗi đêm của những ngày đó.
        var end = to < time.GetUtcNow() ? to : time.GetUtcNow();
        var openDays = new List<DateOnly>();
        for (var d = ShopDay(from, schedule.Zone); DayWindow(d, schedule.Zone).From < end; d = d.AddDays(1))
        {
            var (f, _) = DayWindow(d, schedule.Zone);
            if (Enumerable.Range(0, 24).Any(h => schedule.IsOpen(f.AddHours(h + 0.5))))
            {
                openDays.Add(d);
            }
        }

        double? monitored = c.ExecuteScalar<double?>(
            "SELECT AVG(value) FROM health_sample WHERE metric = 'monitoring_ok' AND ts >= @from AND ts < @to",
            new { from = U(from), to = U(to) });
        var incidents = c.Query<string>("SELECT opened_at FROM incident WHERE opened_at >= @from AND opened_at < @to",
            new { from = U(from), to = U(to) }).Select(t => ShopDay(Parse(t), schedule.Zone)).ToList();
        IReadOnlyList<int>? r0 = incidents.Count == 0 ? null : [.. openDays.Select(d => incidents.Count(i => i == d))];
        return (items, new SiteContext(site, openDays.Count, monitored, r0));
    }

    /// <summary>Một mẫu mỗi phút lúc đang giám sát: 1 nếu mọi thành phần ok (thời gian giám sát thực, 08 mục 8.4). Giữ 14 ngày.</summary>
    public void RecordMonitoring(DateTimeOffset now, bool ok)
    {
        using var c = db.Open();
        c.Execute("INSERT INTO health_sample (ts, metric, value) VALUES (@ts, 'monitoring_ok', @v)", new { ts = Database.Iso(now), v = ok ? 1.0 : 0.0 });
        c.Execute("DELETE FROM health_sample WHERE ts < @t", new { t = Database.Iso(now.AddDays(-14)) });
    }

    private const string SampleSelect =
        """
        SELECT r.id, r.departure_id, r.ticket_id, r.reason, r.weight, r.day, r.label, r.reviewer, r.reviewed_at, r.notes,
               d.t_crossed, d.decision, d.score, d.shadow, d.lighting, d.clip_media_id, d.score_breakdown,
               t.camera_id, t.display_no, t.opened_at, t.closed_at
        FROM review_sample r LEFT JOIN departure d ON d.id = r.departure_id LEFT JOIN ticket t ON t.id = r.ticket_id
        """;

    private static ReviewSampleDto ToDto(SampleRow r) => new(
        r.Id, r.Reason, r.Day, r.Weight, r.DepartureId, r.TicketId, r.CameraId, r.DisplayNo,
        r.TCrossed is null ? null : Parse(r.TCrossed), r.OpenedAt is null ? null : Parse(r.OpenedAt), r.ClosedAt is null ? null : Parse(r.ClosedAt),
        r.Decision, r.Score, r.Lighting, r.ClipMediaId, r.ScoreBreakdown is null ? null : System.Text.Json.JsonDocument.Parse(r.ScoreBreakdown).RootElement.Clone(),
        r.Label, r.Reviewer, r.ReviewedAt is null ? null : Parse(r.ReviewedAt), r.Notes);

    /// <summary>Thời gian trong DB so sánh dạng chuỗi, nên tham số truy vấn luôn ở UTC như lúc ghi (GetUtcNow).</summary>
    private static string U(DateTimeOffset t) => Database.Iso(t.ToUniversalTime());

    private static DateTimeOffset Parse(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture);

    private sealed class SampleRow
    {
        public string Id { get; set; } = "";

        public string? DepartureId { get; set; }

        public string? TicketId { get; set; }

        public string Reason { get; set; } = "";

        public double Weight { get; set; }

        public string? Day { get; set; }

        public string? Label { get; set; }

        public string? Reviewer { get; set; }

        public string? ReviewedAt { get; set; }

        public string? Notes { get; set; }

        public string? TCrossed { get; set; }

        public string? Decision { get; set; }

        public double? Score { get; set; }

        public long? Shadow { get; set; }

        public string? Lighting { get; set; }

        public string? ClipMediaId { get; set; }

        public string? ScoreBreakdown { get; set; }

        public string? CameraId { get; set; }

        public long? DisplayNo { get; set; }

        public string? OpenedAt { get; set; }

        public string? ClosedAt { get; set; }
    }
}
