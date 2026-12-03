using System.Globalization;
using Dapper;

namespace Apg.Edge.Db;

public sealed record OnboardingEvent(DateTimeOffset At, string Step, string Kind, string? Detail = null);

public sealed record OnboardingStepDto(string Step, int Seconds, int Visits);

/// <summary>
/// GET /setup/report (OB-11, docs/tech/10 mục 10.5): thời gian từng màn, số lần sửa đề xuất, số lần cần giúp. Tiêu chí MVP-0:
/// chủ quán tự cài tới "chạy thử" trong ≤ 20 phút.
/// </summary>
public sealed record OnboardingReportDto(
    DateTimeOffset? StartedAt, DateTimeOffset? ShadowStartedAt, int? TotalMinutes, int ActiveMinutes,
    IReadOnlyList<OnboardingStepDto> Steps, int SuggestionsConfirmed, int SuggestionsChanged, int HelpRequests, bool MetTarget);

/// <summary>OB-11: nhật ký các bước cài đặt lần đầu và báo cáo theo quán.</summary>
public sealed class OnboardingStore(Database db, TimeProvider time)
{
    public static readonly string[] Steps = ["welcome", "cameras", "zones", "finish"];
    public static readonly string[] ClientKinds = ["enter", "leave", "help"];

    /// <summary>Một lần mở màn tính tối đa 30 phút: để quên tab thì không làm số liệu phình ra.</summary>
    private static readonly TimeSpan MaxSegment = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan Target = TimeSpan.FromMinutes(20);

    public void Record(string step, string kind, string? detail = null)
    {
        using var c = db.Open();
        c.Execute("INSERT INTO onboarding_event (at, step, kind, detail) VALUES (@at, @step, @kind, @detail)",
            new { at = Database.Iso(time.GetUtcNow()), step, kind, detail });
    }

    /// <summary>Chỉ ghi một lần (ví dụ lần đầu bắt đầu chạy thử).</summary>
    public void RecordOnce(string step, string kind)
    {
        using var c = db.Open();
        c.Execute(
            "INSERT INTO onboarding_event (at, step, kind) SELECT @at, @step, @kind WHERE NOT EXISTS (SELECT 1 FROM onboarding_event WHERE kind = @kind)",
            new { at = Database.Iso(time.GetUtcNow()), step, kind });
    }

    public OnboardingReportDto Report()
    {
        using var c = db.Open();
        var rows = c.Query<(string At, string Step, string Kind, string? Detail)>("SELECT at, step, kind, detail FROM onboarding_event ORDER BY id")
            .Select(r => new OnboardingEvent(DateTimeOffset.Parse(r.At, CultureInfo.InvariantCulture), r.Step, r.Kind, r.Detail));
        return Compute([.. rows]);
    }

    /// <summary>
    /// Thời gian ở mỗi màn = từ "enter" tới "leave" kế tiếp (hoặc "enter" màn khác, hoặc sự kiện cuối), mỗi đoạn tối đa 30 phút.
    /// Tổng thời gian = từ sự kiện đầu tiên tới lúc bắt đầu chạy thử.
    /// </summary>
    public static OnboardingReportDto Compute(IReadOnlyList<OnboardingEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var secs = Steps.ToDictionary(s => s, _ => 0.0, StringComparer.Ordinal);
        var visits = Steps.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
        (string Step, DateTimeOffset At)? open = null;

        void Close(DateTimeOffset at)
        {
            if (open is { } o && secs.TryGetValue(o.Step, out var cur))
            {
                secs[o.Step] = cur + Math.Clamp((at - o.At).TotalSeconds, 0, MaxSegment.TotalSeconds);
            }

            open = null;
        }

        foreach (var e in events)
        {
            if (e.Kind is "enter")
            {
                Close(e.At);
                open = (e.Step, e.At);
                if (visits.TryGetValue(e.Step, out var v))
                {
                    visits[e.Step] = v + 1;
                }
            }
            else if (e.Kind is "leave" && open is { } o && string.Equals(o.Step, e.Step, StringComparison.Ordinal))
            {
                Close(e.At);
            }
        }

        var shadow = events.FirstOrDefault(e => e.Kind is "start_shadow")?.At;
        if (open is not null && events.Count > 0)
        {
            Close(shadow ?? events[^1].At);
        }

        var started = events.Count > 0 ? events[0].At : (DateTimeOffset?)null;
        var total = started is { } s0 && shadow is { } s1 ? (int?)Math.Round((s1 - s0).TotalMinutes) : null;
        var steps = Steps.Select(s => new OnboardingStepDto(s, (int)Math.Round(secs[s]), visits[s])).ToList();
        return new OnboardingReportDto(
            started, shadow, total, (int)Math.Round(steps.Sum(x => x.Seconds) / 60.0), steps,
            events.Count(e => e.Kind is "role_confirmed"), events.Count(e => e.Kind is "role_changed"), events.Count(e => e.Kind is "help"),
            total is { } t && t <= Target.TotalMinutes);
    }
}
