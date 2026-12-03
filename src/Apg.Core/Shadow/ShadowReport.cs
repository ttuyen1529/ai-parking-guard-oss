using Apg.Core.Parking;

namespace Apg.Core.Shadow;

/// <summary>
/// Một mẫu đã (hoặc chưa) gán nhãn trong <c>review_sample</c> (docs/tech/08 mục 8.4).
/// <para><c>Reason</c>: alerted | random_unalerted | lost_ticket | staged. <c>Weight</c> = 1 / tỉ lệ lấy mẫu
/// (lượt rời silent lấy 10% thì mỗi mẫu đại diện 10 lượt), dùng để ước lượng tổng số lượt rời hợp lệ.</para>
/// <para><c>Decision</c> null với mẫu vé lost (hệ thống không thấy lượt rời nào). <c>Label</c>: xem <see cref="ReviewLabels"/>.</para>
/// </summary>
public sealed record ReviewItem(
    string Site,
    string Lighting,
    DateTimeOffset At,
    string Reason,
    DepartureDecision? Decision,
    string? Label,
    double Weight = 1,
    bool DuringOpenHours = true,
    double? LatencyS = null);

/// <summary>Nhãn của đội pilot. Lượt rời thật = legit, theft_staged, theft.</summary>
public static class ReviewLabels
{
    /// <summary>Chủ, người quen hoặc nhân viên lấy xe: không được báo ở mức alert.</summary>
    public const string Legit = "legit";

    /// <summary>Kịch bản dàn dựng (TUY-103): phải báo ít nhất notice.</summary>
    public const string TheftStaged = "theft_staged";

    public const string Theft = "theft";

    /// <summary>Không có xe nào rời đi (track lỗi, bóng, xe chỉ dịch chỗ). Báo ở mức alert là báo giả.</summary>
    public const string NotDeparture = "not_departure";

    /// <summary>Chỉ cho mẫu vé lost: xe đã thực sự rời đi mà hệ thống không thấy lượt rời (bỏ sót).</summary>
    public const string Departed = "departed";

    public const string Unclear = "unclear";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Legit, TheftStaged, Theft, NotDeparture, Departed, Unclear };

    public static bool IsRealDeparture(string? label) => label is Legit or TheftStaged or Theft;
}

/// <summary>Số liệu ngoài mẫu: số ngày mở cửa có dữ liệu, tỉ lệ thời gian giám sát thực, số sự cố R0 mỗi đêm (MVP-0).</summary>
public sealed record SiteContext(string Site, int OpenDays, double? MonitoredFraction, IReadOnlyList<int>? R0IncidentsPerNight = null);

/// <summary>Ngưỡng cổng phát hành (docs/tech/08 mục 8.4, đề xuất, Tuyển chốt). Có cỡ mẫu tối thiểu: thiếu dữ liệu thì không đạt.</summary>
public sealed record GateThresholds
{
    public double MinCoverage { get; init; } = 0.90;

    public double MaxFalseAlertsPer100Legit { get; init; } = 1.0;

    public double MaxFalseAlertsPerStaffedDay { get; init; } = 1.0;

    public double MinStagedRecallNotice { get; init; } = 0.80;

    public double MaxLatencyP95S { get; init; } = 8.0;

    public double MinMonitoredFraction { get; init; } = 0.98;

    public double MaxR0MedianPerNight { get; init; } = 3;

    /// <summary>Cỡ mẫu tối thiểu: lượt rời thật đã gán nhãn mỗi loại ánh sáng, lượt rời hợp lệ ước lượng, kịch bản dàn dựng, ngày.</summary>
    public int MinRealDeparturesPerLighting { get; init; } = 20;

    public double MinLegitEstimated { get; init; } = 100;

    public int MinStaged { get; init; } = 5;

    public int MinOpenDays { get; init; } = 10;
}

public enum GateStatus
{
    Pass,
    Fail,
    Insufficient,
    NotApplicable,
}

/// <summary>Một chỉ số: giá trị, ngưỡng, kết quả. <c>N</c> là cỡ mẫu (hoặc số ngày) đứng sau giá trị.</summary>
public sealed record MetricResult(string Key, string Title, double? Value, string Comparison, double Threshold, GateStatus Status, double N, string? Note = null);

public sealed record LightingMetrics(string Lighting, int RealDepartures, int Missed, double? Coverage, int Staged, double? StagedRecallNotice, double? StagedRecallAlert);

public sealed record SiteReport(
    string Site,
    int Samples,
    int Labeled,
    int Unlabeled,
    double LegitEstimated,
    int FalseAlerts,
    int Notices,
    IReadOnlyList<LightingMetrics> ByLighting,
    IReadOnlyList<MetricResult> Gate,
    GateStatus Overall);

public sealed record ShadowReport(DateTimeOffset GeneratedAt, GateThresholds Thresholds, IReadOnlyList<SiteReport> Sites, GateStatus Overall);

/// <summary>Tính chỉ số shadow mode và cổng đạt/không đạt (TUY-126), tách theo quán và theo ánh sáng day/ir.</summary>
public static class ShadowMetrics
{
    public static readonly IReadOnlyList<string> Lightings = ["day", "ir"];

    public static ShadowReport Build(IEnumerable<ReviewItem> items, IEnumerable<SiteContext> sites, DateTimeOffset now, GateThresholds? thresholds = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(sites);
        var th = thresholds ?? new GateThresholds();
        var bySite = items.GroupBy(i => i.Site, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var ctx = sites.ToDictionary(s => s.Site, StringComparer.Ordinal);
        var names = bySite.Keys.Union(ctx.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var reports = names.Select(n => Site(n, bySite.GetValueOrDefault(n) ?? [], ctx.GetValueOrDefault(n) ?? new SiteContext(n, 0, null), th)).ToList();
        return new ShadowReport(now, th, reports, Combine(reports.Select(r => r.Overall)));
    }

    public static SiteReport Site(string site, IReadOnlyList<ReviewItem> items, SiteContext ctx, GateThresholds th)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(th);
        var labeled = items.Where(i => i.Label is not null && i.Label is not ReviewLabels.Unclear).ToList();
        var departures = labeled.Where(i => i.Decision is not null).ToList();

        var legitEst = departures.Where(i => i.Label is ReviewLabels.Legit).Sum(i => i.Weight);
        var falseAlerts = departures.Where(i => i.Decision >= DepartureDecision.Alert && i.Label is ReviewLabels.Legit or ReviewLabels.NotDeparture).ToList();
        var falseAlertsStaffed = falseAlerts.Count(i => i.DuringOpenHours);
        var notices = items.Count(i => i.Decision is DepartureDecision.Notice);

        var byLight = Lightings.Select(l =>
        {
            var inL = labeled.Where(i => string.Equals(i.Lighting, l, StringComparison.Ordinal)).ToList();
            var real = inL.Where(i => i.Decision is not null && ReviewLabels.IsRealDeparture(i.Label)).ToList();
            var missed = inL.Where(i => i.Decision is null && i.Label is ReviewLabels.Departed).ToList();
            var detW = real.Sum(i => i.Weight);
            var missW = missed.Sum(i => i.Weight);
            var staged = inL.Where(i => i.Reason is "staged" && i.Label is ReviewLabels.TheftStaged or ReviewLabels.Theft).ToList();
            double? Rate(DepartureDecision min) => staged.Count == 0 ? null : staged.Count(s => s.Decision >= min) / (double)staged.Count;
            return new LightingMetrics(l, real.Count, missed.Count, detW + missW > 0 ? detW / (detW + missW) : null,
                staged.Count, Rate(DepartureDecision.Notice), Rate(DepartureDecision.Alert));
        }).ToList();

        var gate = new List<MetricResult>();
        foreach (var l in byLight)
        {
            var n = l.RealDepartures + l.Missed;
            gate.Add(new MetricResult($"coverage_{l.Lighting}", $"Độ phủ ({(l.Lighting is "ir" ? "hồng ngoại" : "ban ngày")})", l.Coverage, ">=", th.MinCoverage,
                n < th.MinRealDeparturesPerLighting ? GateStatus.Insufficient : l.Coverage >= th.MinCoverage ? GateStatus.Pass : GateStatus.Fail, n,
                n < th.MinRealDeparturesPerLighting ? $"cần ≥ {th.MinRealDeparturesPerLighting} lượt rời thật đã gán nhãn" : null));
        }

        double? fa100 = legitEst > 0 ? falseAlerts.Count / legitEst * 100 : null;
        gate.Add(new MetricResult("false_alerts_per_100_legit", "Báo giả mức alert / 100 lượt rời hợp lệ", fa100, "<=", th.MaxFalseAlertsPer100Legit,
            legitEst < th.MinLegitEstimated ? GateStatus.Insufficient : fa100 <= th.MaxFalseAlertsPer100Legit ? GateStatus.Pass : GateStatus.Fail, legitEst,
            legitEst < th.MinLegitEstimated ? $"cần ≥ {th.MinLegitEstimated} lượt rời hợp lệ ước lượng" : null));

        double? faDay = ctx.OpenDays > 0 ? falseAlertsStaffed / (double)ctx.OpenDays : null;
        gate.Add(new MetricResult("false_alerts_per_staffed_day", "Báo giả mức alert / ngày có nhân viên", faDay, "<=", th.MaxFalseAlertsPerStaffedDay,
            ctx.OpenDays < th.MinOpenDays ? GateStatus.Insufficient : faDay <= th.MaxFalseAlertsPerStaffedDay ? GateStatus.Pass : GateStatus.Fail, ctx.OpenDays,
            ctx.OpenDays < th.MinOpenDays ? $"cần ≥ {th.MinOpenDays} ngày" : null));

        var stagedAll = labeled.Where(i => i.Reason is "staged" && i.Label is ReviewLabels.TheftStaged or ReviewLabels.Theft).ToList();
        double? recall = stagedAll.Count > 0 ? stagedAll.Count(s => s.Decision >= DepartureDecision.Notice) / (double)stagedAll.Count : null;
        gate.Add(new MetricResult("staged_recall_notice", "Recall kịch bản dàn dựng (≥ notice)", recall, ">=", th.MinStagedRecallNotice,
            stagedAll.Count < th.MinStaged ? GateStatus.Insufficient : recall >= th.MinStagedRecallNotice ? GateStatus.Pass : GateStatus.Fail, stagedAll.Count,
            stagedAll.Count < th.MinStaged ? $"cần ≥ {th.MinStaged} kịch bản" : null));

        var lat = items.Where(i => i.Decision >= DepartureDecision.Notice && i.LatencyS is not null).Select(i => i.LatencyS!.Value).ToList();
        var p95 = Percentile(lat, 0.95);
        gate.Add(new MetricResult("latency_p95_s", "Độ trễ p95 (giây)", p95, "<=", th.MaxLatencyP95S,
            lat.Count < th.MinStaged ? GateStatus.Insufficient : p95 <= th.MaxLatencyP95S ? GateStatus.Pass : GateStatus.Fail, lat.Count));

        gate.Add(new MetricResult("monitored_fraction", "Thời gian giám sát thực", ctx.MonitoredFraction, ">=", th.MinMonitoredFraction,
            ctx.MonitoredFraction is null ? GateStatus.Insufficient : ctx.MonitoredFraction >= th.MinMonitoredFraction ? GateStatus.Pass : GateStatus.Fail, ctx.OpenDays));

        if (ctx.R0IncidentsPerNight is { Count: > 0 } r0)
        {
            var med = Percentile([.. r0.Select(v => (double)v)], 0.5);
            gate.Add(new MetricResult("r0_median_per_night", "MVP-0: trung vị sự cố R0 mỗi đêm", med, "<=", th.MaxR0MedianPerNight,
                med <= th.MaxR0MedianPerNight ? GateStatus.Pass : GateStatus.Fail, r0.Count));
        }

        return new SiteReport(site, items.Count, labeled.Count, items.Count(i => i.Label is null), Math.Round(legitEst, 1), falseAlerts.Count, notices,
            byLight, gate, Combine(gate.Select(g => g.Status)));
    }

    /// <summary>Đạt khi mọi chỉ số đạt; có chỉ số không đạt thì không đạt; còn lại (thiếu dữ liệu) thì chưa đủ.</summary>
    public static GateStatus Combine(IEnumerable<GateStatus> statuses)
    {
        var s = statuses.Where(x => x is not GateStatus.NotApplicable).ToList();
        return s.Count == 0 ? GateStatus.Insufficient
            : s.Contains(GateStatus.Fail) ? GateStatus.Fail
            : s.Contains(GateStatus.Insufficient) ? GateStatus.Insufficient
            : GateStatus.Pass;
    }

    /// <summary>Phân vị kiểu nearest-rank. Null khi rỗng.</summary>
    public static double? Percentile(IReadOnlyList<double> v, double q)
    {
        if (v.Count == 0)
        {
            return null;
        }

        var s = v.Order().ToList();
        return s[Math.Clamp((int)Math.Ceiling(q * s.Count) - 1, 0, s.Count - 1)];
    }
}
