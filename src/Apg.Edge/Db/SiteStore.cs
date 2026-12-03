using System.Globalization;
using System.Text.Json;
using Apg.Core;
using Apg.Core.Schedule;
using Apg.Edge.Api;
using Apg.Edge.Json;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>Bảng site (1 dòng), schedule_rule/schedule_exception, setting, staff_mode_session.</summary>
public sealed class SiteStore(Database db, TimeProvider time)
{
    public sealed class SiteRow
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Timezone { get; set; } = "Asia/Ho_Chi_Minh";
        public string Mode { get; set; } = "after_hours_only";
        public string AlertMode { get; set; } = "shadow";
        public string R0Mode { get; set; } = "shadow";
        public bool MonitoringEnabled { get; set; } = true;
        public DateTimeOffset? PauseUntil { get; set; }
        public DateTimeOffset? UnattendedUntil { get; set; }
        public int RetentionHours { get; set; } = 48;
        public DateTimeOffset? ShadowStartedAt { get; set; }
        public int ShadowTargetDays { get; set; } = 14;

        public SiteMonitoring Monitoring => new(MonitoringEnabled, PauseUntil, UnattendedUntil);

        public bool R0Shadow => !string.Equals(R0Mode, "live", StringComparison.Ordinal);
    }

    /// <summary>Tạo dòng site mặc định nếu chưa có (lần chạy đầu).</summary>
    public SiteRow EnsureSite(string? name = null)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<SiteRow>("SELECT * FROM site LIMIT 1");
        if (row is not null)
        {
            return row;
        }

        var now = time.GetUtcNow();
        row = new SiteRow { Id = Ids.New("site", time), Name = name ?? "Cửa hàng", ShadowStartedAt = now };
        c.Execute(
            "INSERT INTO site (id, name, shadow_started_at, created_at) VALUES (@Id, @Name, @Started, @Now)",
            new { row.Id, row.Name, Started = Database.Iso(now), Now = Database.Iso(now) });
        return row;
    }

    public SiteRow Get()
    {
        using var c = db.Open();
        return c.QuerySingleOrDefault<SiteRow>("SELECT * FROM site LIMIT 1") ?? EnsureSite();
    }

    public SiteRow Patch(SitePatch p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var cur = Get();
        var startShadow = (p.AlertMode == Api.AlertMode.Shadow && !string.Equals(cur.AlertMode, "shadow", StringComparison.Ordinal))
            || (p.R0Mode == Api.AlertMode.Shadow && !cur.R0Shadow);
        using var c = db.Open();
        c.Execute(
            """
            UPDATE site SET
              name = COALESCE(@Name, name),
              alert_mode = COALESCE(@AlertMode, alert_mode),
              r0_mode = COALESCE(@R0Mode, r0_mode),
              retention_hours = COALESCE(@RetentionHours, retention_hours),
              monitoring_enabled = COALESCE(@MonitoringEnabled, monitoring_enabled),
              shadow_started_at = CASE WHEN @StartShadow THEN @Now ELSE shadow_started_at END
            """,
            new
            {
                p.Name,
                AlertMode = Snake(p.AlertMode),
                R0Mode = Snake(p.R0Mode),
                RetentionHours = p.RetentionHours is { } h ? Math.Clamp(h, 24, 72) : (int?)null,
                p.MonitoringEnabled,
                StartShadow = startShadow,
                Now = Database.Iso(time.GetUtcNow()),
            });
        return Get();
    }

    public SiteRow SetPause(DateTimeOffset? until) => SetColumn("pause_until", until);

    public SiteRow SetUnattended(DateTimeOffset? until) => SetColumn("unattended_until", until);

    public ShopSchedule LoadSchedule()
    {
        var dto = GetScheduleDto();
        return ToSchedule(dto);
    }

    public static ShopSchedule ToSchedule(ScheduleDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return new ShopSchedule(
            dto.Weekly.Select(w => new WeeklyWindow(w.Weekday, ParseTime(w.OpenTime), ParseTime(w.CloseTime))),
            dto.Exceptions.Select(e => new DayOverride(
                DateOnly.ParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                string.Equals(e.Kind, "custom", StringComparison.Ordinal) ? DayOverrideKind.Custom : DayOverrideKind.Closed,
                e.OpenTime is null ? null : ParseTime(e.OpenTime),
                e.CloseTime is null ? null : ParseTime(e.CloseTime))));
    }

    public ScheduleDto GetScheduleDto()
    {
        using var c = db.Open();
        var weekly = c.Query<(long Weekday, string OpenTime, string CloseTime)>("SELECT weekday, open_time, close_time FROM schedule_rule ORDER BY weekday, open_time")
            .Select(r => new WeeklyRuleDto((int)r.Weekday, r.OpenTime, r.CloseTime)).ToList();
        var ex = c.Query<(string Date, string Kind, string? OpenTime, string? CloseTime, string? Note)>("SELECT date, kind, open_time, close_time, note FROM schedule_exception ORDER BY date")
            .Select(r => new ScheduleExceptionDto(r.Date, r.Kind, r.OpenTime, r.CloseTime, r.Note)).ToList();
        return new ScheduleDto(weekly, ex);
    }

    /// <summary>Thay toàn bộ lịch. Ném <see cref="ArgumentException"/> nếu dữ liệu sai định dạng.</summary>
    public ScheduleDto PutSchedule(ScheduleDto s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _ = ToSchedule(s); // kiểm định dạng trước khi ghi
        if (s.Weekly.Any(w => w.Weekday is < 0 or > 6))
        {
            throw new ArgumentException("weekday phải trong 0..6 (0 = Thứ Hai)", nameof(s));
        }

        using var c = db.Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM schedule_rule; DELETE FROM schedule_exception;", transaction: tx);
        foreach (var w in s.Weekly)
        {
            c.Execute("INSERT INTO schedule_rule (id, weekday, open_time, close_time) VALUES (@Id, @Weekday, @OpenTime, @CloseTime)",
                new { Id = Ids.New("sch", time), w.Weekday, w.OpenTime, w.CloseTime }, tx);
        }

        foreach (var e in s.Exceptions)
        {
            c.Execute("INSERT INTO schedule_exception (date, kind, open_time, close_time, note) VALUES (@Date, @Kind, @OpenTime, @CloseTime, @Note)", e, tx);
        }

        tx.Commit();
        return GetScheduleDto();
    }

    public T GetSetting<T>(string key, T fallback)
    {
        using var c = db.Open();
        var v = c.QuerySingleOrDefault<string>("SELECT value FROM setting WHERE key = @key", new { key });
        return v is null ? fallback : JsonSerializer.Deserialize<T>(v, ApiJson.Options) ?? fallback;
    }

    public void SetSetting<T>(string key, T value)
    {
        using var c = db.Open();
        c.Execute("INSERT INTO setting (key, value) VALUES (@key, @v) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
            new { key, v = JsonSerializer.Serialize(value, ApiJson.Options) });
    }

    public StaffModeDto GetStaffMode()
    {
        using var c = db.Open();
        var now = time.GetUtcNow();
        var row = c.QuerySingleOrDefault<(string StartedBy, string EndsAt)?>(
            "SELECT started_by, ends_at FROM staff_mode_session WHERE ended_at IS NULL ORDER BY started_at DESC LIMIT 1");
        if (row is { } r && DateTimeOffset.Parse(r.EndsAt, CultureInfo.InvariantCulture) > now)
        {
            return new StaffModeDto(true, r.StartedBy, DateTimeOffset.Parse(r.EndsAt, CultureInfo.InvariantCulture));
        }

        return new StaffModeDto(false, null, null);
    }

    public StaffModeDto StartStaffMode(string by, int minutes)
    {
        var now = time.GetUtcNow();
        using var c = db.Open();
        c.Execute("UPDATE staff_mode_session SET ended_at = @Now WHERE ended_at IS NULL", new { Now = Database.Iso(now) });
        c.Execute("INSERT INTO staff_mode_session (id, started_by, started_at, ends_at) VALUES (@Id, @By, @Now, @Ends)",
            new { Id = Ids.New("stm", time), By = by, Now = Database.Iso(now), Ends = Database.Iso(now.AddMinutes(Math.Clamp(minutes, 5, 15))) });
        return GetStaffMode();
    }

    public StaffModeDto StopStaffMode()
    {
        using var c = db.Open();
        c.Execute("UPDATE staff_mode_session SET ended_at = @Now WHERE ended_at IS NULL", new { Now = Database.Iso(time.GetUtcNow()) });
        return GetStaffMode();
    }

    private SiteRow SetColumn(string column, DateTimeOffset? until)
    {
        using var c = db.Open();
        c.Execute($"UPDATE site SET {column} = @v", new { v = Database.Iso(until) });
        return Get();
    }

    private static TimeOnly ParseTime(string s) => TimeOnly.ParseExact(s, "HH:mm", CultureInfo.InvariantCulture);

    internal static string? Snake<TEnum>(TEnum? v)
        where TEnum : struct, Enum =>
        v is { } e ? JsonNamingPolicy.SnakeCaseLower.ConvertName(e.ToString()) : null;
}
