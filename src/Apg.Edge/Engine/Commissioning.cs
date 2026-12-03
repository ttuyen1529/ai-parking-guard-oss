using System.Collections.Concurrent;
using System.Text.Json;
using Apg.Core;
using Apg.Core.Events;
using Apg.Edge.Api;
using Apg.Edge.Db;
using Apg.Edge.Json;
using Dapper;

namespace Apg.Edge.Engine;

/// <summary>
/// Nghiệm thu lắp đặt bản MVP-0 (docs/ui-ux 5.5, TUY-125): mỗi lượt "exit" là người lắp đặt đi/dắt xe qua một lối ra,
/// hệ thống ghi đầu ghi có bắn sự kiện cho camera đó không, có lọc người/xe không, và độ trễ.
/// Lượt "unplug" là rút dây camera 15 giây: đạt khi đầu ghi báo mất hình hoặc luồng sự kiện báo lỗi.
/// Phần AI (thấy xe rời, qua vạch) thuộc MVP-1.
/// </summary>
public sealed class Commissioning(Database db, DeviceStore devices, SiteStore site, GuardEngine engine, TimeProvider time)
{
    private readonly ConcurrentDictionary<string, Guid> _taps = new(StringComparer.Ordinal);

    public CommissioningRunDto Start(string by)
    {
        var id = Ids.New("run", time);
        using var c = db.Open();
        c.Execute("INSERT INTO commissioning_run (id, started_at, started_by) VALUES (@id, @t, @by)", new { id, t = Database.Iso(time.GetUtcNow()), by });
        return Get(id)!;
    }

    public WalkDto StartWalk(string runId, WalkRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var cam = devices.Camera(req.CameraId ?? "") ?? throw new ArgumentException("Không có camera này.", nameof(req));
        var kind = req.Kind is "unplug" ? "unplug" : "exit";
        var id = Ids.New("walk", time);
        using (var c = db.Open())
        {
            c.Execute(
                "INSERT INTO commissioning_walk (id, run_id, kind, camera_id, exit_zone_id, lighting, started_at) VALUES (@id, @runId, @kind, @camId, @zone, @light, @t)",
                new { id, runId, kind, camId = cam.Id, zone = req.ExitZoneId, light = req.Lighting is "ir" ? "ir" : "day", t = Database.Iso(time.GetUtcNow()) });
        }

        _taps[id] = engine.StartTap(cam.DeviceId);
        return Walks(runId).Single(w => string.Equals(w.Id, id, StringComparison.Ordinal));
    }

    public WalkDto? StopWalk(string runId, string walkId)
    {
        var w = Walks(runId).SingleOrDefault(x => string.Equals(x.Id, walkId, StringComparison.Ordinal));
        if (w is null || w.StoppedAt is not null || !_taps.TryRemove(walkId, out var tap))
        {
            return w;
        }

        var cam = devices.Camera(w.CameraId);
        var events = engine.StopTap(tap).Where(e => cam is not null && e.Channel == cam.Channel && e.Kind != NvrEventKind.Heartbeat).ToList();
        var dev = cam is null ? null : devices.Device(cam.DeviceId);
        bool passed, seen, smart;
        long? latency = null;
        if (string.Equals(w.Kind, "unplug", StringComparison.Ordinal))
        {
            seen = events.Any(e => e.Kind is NvrEventKind.VideoLoss or NvrEventKind.Tamper)
                || dev?.Status is "offline";
            smart = false;
            passed = seen;
        }
        else
        {
            var useful = events.Where(e => e.State != EventState.Stop && e.Kind is NvrEventKind.Intrusion or NvrEventKind.LineCross
                or NvrEventKind.RegionEnter or NvrEventKind.Motion).ToList();
            seen = useful.Count > 0;
            smart = useful.Any(e => e.Kind != NvrEventKind.Motion || e.Target != EventTarget.Unknown);
            latency = useful.Count > 0 ? (long)(useful.Min(e => e.TsReceived) - w.StartedAt).TotalMilliseconds : null;
            passed = smart;
        }

        var items = events.Take(50).Select(e => new EventTestItem(e.TsReceived, e.Channel, cam?.Id, cam?.Name, EnumText.Snake(e.Kind), EnumText.Snake(e.State),
            EnumText.Snake(e.Target), e.RuleId, e.Direction is { } d ? EnumText.Snake(d) : null)).ToList();
        using (var c = db.Open())
        {
            c.Execute(
                """
                UPDATE commissioning_walk SET stopped_at = @t, passed = @passed, nvr_event_seen = @seen, smart_event = @smart,
                  latency_ms = @latency, events = @events WHERE id = @walkId
                """,
                new { t = Database.Iso(time.GetUtcNow()), passed, seen, smart, latency, events = JsonSerializer.Serialize(items, ApiJson.Options), walkId });
        }

        return Walks(runId).Single(x => string.Equals(x.Id, walkId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Ghi kết luận. Không cho nâng mức hơn đề xuất khi có lượt trượt (docs/ui-ux 5.5). Quán được hỗ trợ thì bắt đầu chạy thử
    /// 14 ngày (r0_mode = shadow).
    /// </summary>
    public CommissioningRunDto Finish(string runId, CommissioningFinish f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var run = Get(runId) ?? throw new KeyNotFoundException(runId);
        if (f.Mode is not ("full" or "after_hours_only" or "unsupported"))
        {
            throw new ArgumentException("mode phải là full, after_hours_only hoặc unsupported.", nameof(f));
        }

        if (Rank(f.Mode) > Rank(run.SuggestedMode))
        {
            throw new InvalidOperationException($"Không được chọn mức cao hơn đề xuất ({run.SuggestedMode}): {run.SuggestionReason}");
        }

        foreach (var w in run.Walks.Where(w => w.StoppedAt is null))
        {
            StopWalk(runId, w.Id);
        }

        using (var c = db.Open())
        {
            c.Execute("UPDATE commissioning_run SET finished_at = @t, mode = @mode, notes = @notes WHERE id = @runId",
                new { t = Database.Iso(time.GetUtcNow()), mode = f.Mode, notes = f.Notes, runId });
            c.Execute("UPDATE site SET mode = @mode", new { mode = f.Mode });
        }

        if (!string.Equals(f.Mode, "unsupported", StringComparison.Ordinal))
        {
            site.Patch(new SitePatch(null, AlertMode.Shadow, AlertMode.Shadow, null, null));
        }

        engine.Invalidate();
        return Get(runId)!;
    }

    public CommissioningRunDto? Get(string id)
    {
        using var c = db.Open();
        var r = c.QuerySingleOrDefault<(string Id, string StartedAt, string? FinishedAt, string? Mode, string? Notes)?>(
            "SELECT id, started_at, finished_at, mode, notes FROM commissioning_run WHERE id = @id", new { id });
        if (r is not { } run)
        {
            return null;
        }

        var walks = Walks(id);
        var (suggest, reason) = Suggest(walks);
        return new CommissioningRunDto(run.Id, Parse(run.StartedAt)!.Value, Parse(run.FinishedAt), run.Mode, run.Notes, walks, suggest, reason);
    }

    public CommissioningRunDto? Latest()
    {
        using var c = db.Open();
        var id = c.QuerySingleOrDefault<string>("SELECT id FROM commissioning_run ORDER BY started_at DESC LIMIT 1");
        return id is null ? null : Get(id);
    }

    /// <summary>
    /// MVP-0 chưa có AI nên tối đa là after_hours_only. Đạt khi: mọi lượt "exit" đã chạy đều có sự kiện phân tích,
    /// có ít nhất một lượt exit, và nếu đã thử rút dây thì phải đạt.
    /// </summary>
    internal static (string Mode, string Reason) Suggest(IReadOnlyList<WalkDto> walks)
    {
        var exits = walks.Where(w => string.Equals(w.Kind, "exit", StringComparison.Ordinal) && w.Passed is not null).ToList();
        var unplugs = walks.Where(w => string.Equals(w.Kind, "unplug", StringComparison.Ordinal) && w.Passed is not null).ToList();
        if (exits.Count == 0)
        {
            return ("unsupported", "Chưa có lượt thử lối ra nào.");
        }

        if (exits.All(w => w.NvrEventSeen != true))
        {
            return ("unsupported", "Đầu ghi không bắn sự kiện nào khi đi qua lối ra.");
        }

        if (exits.Any(w => w.Passed != true))
        {
            return ("unsupported", $"{exits.Count(w => w.Passed != true)}/{exits.Count} lượt thử lối ra không có sự kiện xâm nhập/vượt vạch lọc người-xe.");
        }

        if (unplugs.Any(w => w.Passed != true))
        {
            return ("unsupported", "Rút dây camera mà hệ thống không phát hiện mất hình.");
        }

        return ("after_hours_only", unplugs.Count == 0
            ? "Mọi lối ra đều có sự kiện đầu ghi. Nên thử thêm rút dây camera. Ban ngày (full) cần AI ở MVP-1."
            : "Mọi lối ra đều có sự kiện đầu ghi và phát hiện được rút dây. Ban ngày (full) cần AI ở MVP-1.");
    }

    private IReadOnlyList<WalkDto> Walks(string runId)
    {
        using var c = db.Open();
        var rows = c.Query<(string Id, string Kind, string CameraId, string? ExitZoneId, string Lighting, string StartedAt, string? StoppedAt,
            long? Passed, long? NvrEventSeen, long? SmartEvent, long? LatencyMs, string? Events)>(
            "SELECT id, kind, camera_id, exit_zone_id, lighting, started_at, stopped_at, passed, nvr_event_seen, smart_event, latency_ms, events FROM commissioning_walk WHERE run_id = @runId ORDER BY started_at",
            new { runId });
        return [.. rows.Select(r => new WalkDto(r.Id, r.Kind, r.CameraId, devices.Camera(r.CameraId)?.Name, r.ExitZoneId, r.Lighting,
            Parse(r.StartedAt)!.Value, Parse(r.StoppedAt), B(r.Passed), B(r.NvrEventSeen), B(r.SmartEvent), r.LatencyMs,
            r.Events is null ? [] : JsonSerializer.Deserialize<List<EventTestItem>>(r.Events, ApiJson.Options) ?? []))];
    }

    private static bool? B(long? v) => v is null ? null : v != 0;

    private static DateTimeOffset? Parse(string? s) => s is null ? null : DateTimeOffset.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static int Rank(string mode) => mode switch
    {
        "full" => 2,
        "after_hours_only" => 1,
        _ => 0,
    };
}
