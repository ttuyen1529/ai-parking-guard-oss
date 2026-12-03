using Apg.Core.Parking;
using Apg.Core.Shadow;

namespace Apg.Core.Tests.Shadow;

public sealed class ShadowMetricsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7));

    private static ReviewItem Dep(string label, DepartureDecision d, string light = "day", double w = 1, string reason = "alerted", double? lat = 3, bool open = true) =>
        new("q1", light, T0, reason, d, label, w, open, lat);

    private static ReviewItem Lost(string label, string light = "day") => new("q1", light, T0, "lost_ticket", null, label);

    /// <summary>Quán đủ dữ liệu, đạt mọi ngưỡng: 30 lượt rời thật mỗi loại ánh sáng, 1 bỏ sót, ~150 lượt hợp lệ ước lượng.</summary>
    private static List<ReviewItem> Passing()
    {
        var items = new List<ReviewItem>();
        foreach (var light in ShadowMetrics.Lightings)
        {
            items.AddRange(Enumerable.Range(0, 5).Select(_ => Dep(ReviewLabels.Legit, DepartureDecision.Notice, light)));
            items.AddRange(Enumerable.Range(0, 20).Select(_ => Dep(ReviewLabels.Legit, DepartureDecision.Silent, light, w: 3.5, reason: "random_unalerted", lat: null)));
            items.AddRange(Enumerable.Range(0, 5).Select(_ => Dep(ReviewLabels.TheftStaged, DepartureDecision.Alert, light, reason: "staged")));
            items.Add(Lost(ReviewLabels.Departed, light));
        }

        return items;
    }

    private static readonly SiteContext Ctx = new("q1", OpenDays: 14, MonitoredFraction: 0.995);

    [Fact]
    public void Site_with_enough_good_data_passes_the_gate()
    {
        var r = ShadowMetrics.Build(Passing(), [Ctx], T0);
        var site = Assert.Single(r.Sites);
        Assert.Equal(GateStatus.Pass, r.Overall);
        Assert.All(site.Gate, g => Assert.Equal(GateStatus.Pass, g.Status));
        var day = site.ByLighting.Single(l => l.Lighting == "day");
        Assert.Equal(30, day.RealDepartures);
        Assert.Equal(1, day.Missed);
        Assert.Equal(1.0, day.StagedRecallNotice);
        Assert.Equal(150, site.LegitEstimated); // 2 × (5 + 20 × 3,5)
    }

    [Fact]
    public void Missed_departures_on_ir_fail_coverage_for_ir_only()
    {
        var items = Passing();
        items.AddRange(Enumerable.Range(0, 10).Select(_ => Lost(ReviewLabels.Departed, "ir")));
        var site = ShadowMetrics.Build(items, [Ctx], T0).Sites[0];
        Assert.Equal(GateStatus.Pass, site.Gate.Single(g => g.Key == "coverage_day").Status);
        var ir = site.Gate.Single(g => g.Key == "coverage_ir");
        Assert.Equal(GateStatus.Fail, ir.Status);
        Assert.Equal(80 / 91.0, ir.Value!.Value, 6); // trọng số: 5 + 20 × 3,5 + 5 phát hiện, 11 bỏ sót
        Assert.Equal(GateStatus.Fail, site.Overall);
    }

    [Fact]
    public void Alert_on_legit_or_non_departure_counts_as_false_alert_using_weights()
    {
        var items = Passing();
        items.Add(Dep(ReviewLabels.Legit, DepartureDecision.Alert));
        items.Add(Dep(ReviewLabels.NotDeparture, DepartureDecision.Critical));
        items.Add(Dep(ReviewLabels.NotDeparture, DepartureDecision.Notice)); // notice không tính là báo giả mức alert
        var site = ShadowMetrics.Build(items, [Ctx], T0).Sites[0];
        Assert.Equal(2, site.FalseAlerts);
        var fa = site.Gate.Single(g => g.Key == "false_alerts_per_100_legit");
        Assert.Equal(2 / 151.0 * 100, fa.Value!.Value, 6);
        Assert.Equal(GateStatus.Fail, fa.Status);
        Assert.Equal(2 / 14.0, site.Gate.Single(g => g.Key == "false_alerts_per_staffed_day").Value!.Value, 6);
    }

    [Fact]
    public void Staged_recall_counts_notice_and_above()
    {
        var items = Passing().Where(i => i.Reason != "staged").ToList();
        items.AddRange([
            Dep(ReviewLabels.TheftStaged, DepartureDecision.Notice, reason: "staged"),
            Dep(ReviewLabels.TheftStaged, DepartureDecision.Silent, reason: "staged"),
            Dep(ReviewLabels.TheftStaged, DepartureDecision.Alert, reason: "staged"),
            Dep(ReviewLabels.TheftStaged, DepartureDecision.Alert, reason: "staged"),
            Dep(ReviewLabels.TheftStaged, DepartureDecision.Silent, reason: "staged"),
        ]);
        var site = ShadowMetrics.Build(items, [Ctx], T0).Sites[0];
        var rec = site.Gate.Single(g => g.Key == "staged_recall_notice");
        Assert.Equal(0.6, rec.Value!.Value, 6);
        Assert.Equal(GateStatus.Fail, rec.Status);
        Assert.Equal(0.4, site.ByLighting.Single(l => l.Lighting == "day").StagedRecallAlert!.Value, 6);
    }

    [Fact]
    public void Too_little_data_is_insufficient_not_pass()
    {
        var site = ShadowMetrics.Build([Dep(ReviewLabels.Legit, DepartureDecision.Silent)], [new SiteContext("q1", 2, null)], T0).Sites[0];
        Assert.Equal(GateStatus.Insufficient, site.Overall);
        Assert.DoesNotContain(site.Gate, g => g.Status == GateStatus.Pass && g.Key.StartsWith("coverage", StringComparison.Ordinal));
    }

    [Fact]
    public void Unlabeled_and_unclear_samples_are_excluded_but_reported()
    {
        var items = Passing();
        items.Add(Dep(null!, DepartureDecision.Alert));
        items.Add(Dep(ReviewLabels.Unclear, DepartureDecision.Alert));
        var site = ShadowMetrics.Build(items, [Ctx], T0).Sites[0];
        Assert.Equal(1, site.Unlabeled);
        Assert.Equal(0, site.FalseAlerts);
        Assert.Equal(GateStatus.Pass, site.Overall);
    }

    [Fact]
    public void Latency_p95_and_uptime_and_r0_gate()
    {
        var items = Passing();
        items.AddRange(Enumerable.Range(0, 3).Select(_ => Dep(ReviewLabels.Legit, DepartureDecision.Notice, lat: 12)));
        var site = ShadowMetrics.Build(items, [Ctx with { MonitoredFraction = 0.95, R0IncidentsPerNight = [1, 5, 6, 7] }], T0).Sites[0];
        Assert.Equal(GateStatus.Fail, site.Gate.Single(g => g.Key == "latency_p95_s").Status);
        Assert.Equal(GateStatus.Fail, site.Gate.Single(g => g.Key == "monitored_fraction").Status);
        var r0 = site.Gate.Single(g => g.Key == "r0_median_per_night");
        Assert.Equal(5, r0.Value);
        Assert.Equal(GateStatus.Fail, r0.Status);
    }

    [Fact]
    public void Sites_are_reported_separately_and_overall_needs_all()
    {
        var other = Passing().Select(i => i with { Site = "q2" }).Take(3).ToList();
        var r = ShadowMetrics.Build([.. Passing(), .. other], [Ctx, new SiteContext("q2", 14, 0.99)], T0);
        Assert.Equal(["q1", "q2"], r.Sites.Select(s => s.Site));
        Assert.Equal(GateStatus.Pass, r.Sites[0].Overall);
        Assert.Equal(GateStatus.Insufficient, r.Sites[1].Overall);
        Assert.Equal(GateStatus.Insufficient, r.Overall);
    }

    [Theory]
    [InlineData(new double[] { }, null)]
    [InlineData(new double[] { 4 }, 4.0)]
    [InlineData(new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 }, 19.0)]
    public void Percentile_is_nearest_rank(double[] v, double? expected) => Assert.Equal(expected, ShadowMetrics.Percentile(v, 0.95));
}
