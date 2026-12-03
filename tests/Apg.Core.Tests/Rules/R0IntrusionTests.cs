using System.Text.Json;
using Apg.Core.Alerts;
using Apg.Core.Events;
using Apg.Core.Rules;
using Apg.Core.Schedule;

namespace Apg.Core.Tests.Rules;

public sealed class R0IntrusionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 23, 14, 5, TimeSpan.FromHours(7));
    private static readonly CameraContext Armed = new("cam_2", "Bãi xe", Armed: true);

    private int _ids;

    private R0Intrusion NewRule() => new(() => $"inc{++_ids}");

    private static NvrEvent Ev(double atSec, NvrEventKind kind = NvrEventKind.Intrusion, EventTarget target = EventTarget.Human,
        string? rule = "1", EventState state = EventState.Start) =>
        new("nvr-1", 2, kind, state, target, rule, null, null, T0.AddSeconds(atSec), default(JsonElement));

    [Fact]
    public void IntrusionOnArmedCamera_OpensHighIncident_WithTwoSnapshots()
    {
        var r = NewRule().Handle(Ev(0), Armed);

        var opened = Assert.IsType<IncidentOpened>(Assert.Single(r.Changes));
        Assert.Equal(IncidentSeverity.High, opened.Incident.Severity);
        Assert.Equal("R0", opened.Incident.Rule);
        Assert.Equal([TimeSpan.Zero, TimeSpan.FromSeconds(2)], r.Snapshots.Select(s => s.Delay));
    }

    [Fact]
    public void NotArmed_StopEvents_AndOtherKinds_AreIgnored()
    {
        var rule = NewRule();
        Assert.Empty(rule.Handle(Ev(0), Armed with { Armed = false }).Changes);
        Assert.Empty(rule.Handle(Ev(0, state: EventState.Stop), Armed).Changes);
        Assert.Empty(rule.Handle(Ev(0, kind: NvrEventKind.VideoLoss), Armed).Changes);
        Assert.Empty(rule.Handle(Ev(0, kind: NvrEventKind.RegionExit), Armed).Changes);
    }

    [Fact]
    public void WithinDebounce_MergesIntoOpenIncident_AfterDebounce_OpensNew()
    {
        var rule = NewRule();
        rule.Handle(Ev(0), Armed);
        var merged = Assert.IsType<IncidentUpdated>(Assert.Single(rule.Handle(Ev(15), Armed).Changes));
        Assert.Equal(2, merged.Incident.EventCount);
        Assert.False(merged.Upgraded);

        // 20 s tính từ sự kiện cuối (15 s), nên 34 s vẫn gộp, 56 s thì mới.
        Assert.IsType<IncidentUpdated>(Assert.Single(rule.Handle(Ev(34), Armed).Changes));
        Assert.IsType<IncidentOpened>(Assert.Single(rule.Handle(Ev(56), Armed).Changes));
    }

    [Fact]
    public void DifferentRuleIds_AreSeparateIncidents()
    {
        var rule = NewRule();
        rule.Handle(Ev(0, rule: "1"), Armed);
        Assert.IsType<IncidentOpened>(Assert.Single(rule.Handle(Ev(1, rule: "2"), Armed).Changes));
        Assert.Equal(2, rule.OpenIncidents.Count);
    }

    [Fact]
    public void RawMotion_NeedsPermission_AndTwoEventsInTenSeconds()
    {
        var rule = NewRule();
        var withMotion = Armed with { AllowRawMotion = true };
        Assert.Empty(rule.Handle(Ev(0, NvrEventKind.Motion, EventTarget.Unknown), Armed).Changes);

        Assert.Empty(rule.Handle(Ev(0, NvrEventKind.Motion, EventTarget.Unknown), withMotion).Changes);
        Assert.Empty(rule.Handle(Ev(11, NvrEventKind.Motion, EventTarget.Unknown), withMotion).Changes); // quá 10 s
        var opened = Assert.IsType<IncidentOpened>(Assert.Single(rule.Handle(Ev(15, NvrEventKind.Motion, EventTarget.Unknown), withMotion).Changes));
        Assert.Equal(IncidentSeverity.Medium, opened.Incident.Severity);
    }

    [Fact]
    public void TargetFilter_IsRespected()
    {
        var humansOnly = Armed with { Targets = new HashSet<EventTarget> { EventTarget.Human } };
        Assert.Empty(NewRule().Handle(Ev(0, target: EventTarget.Vehicle), humansOnly).Changes);
    }

    [Fact]
    public void AutoClosesAfterTwoMinutesOfSilence()
    {
        var rule = NewRule();
        rule.Handle(Ev(0), Armed);
        rule.Handle(Ev(10), Armed);
        Assert.Empty(rule.Sweep(T0.AddSeconds(129)));
        var closed = Assert.Single(rule.Sweep(T0.AddSeconds(130)));
        Assert.Equal(IncidentCloseReason.Timeout, closed.Incident.CloseReason);
        Assert.Empty(rule.OpenIncidents);
    }

    [Fact]
    public void Bridge_HighBecomesAlertWithVietnameseTitle_MergeIsSilent()
    {
        var rule = NewRule();
        var opened = rule.Handle(Ev(0), Armed).Changes[0];
        var req = R0AlertBridge.ToAlert(opened, "Bãi xe", shadow: false, ShopSchedule.VietnamTime);

        Assert.NotNull(req);
        Assert.Equal(AlertLevel.Alert, req.Level);
        Assert.Equal("Có người vào khu để xe lúc 23:14 (Bãi xe)", req.Title);
        Assert.Null(R0AlertBridge.ToAlert(rule.Handle(Ev(5), Armed).Changes[0], "Bãi xe", false, ShopSchedule.VietnamTime));
    }
}
