using Apg.Core.Alerts;

namespace Apg.Core.Tests.Alerts;

public sealed class AlertManagerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 23, 14, 5, TimeSpan.FromHours(7));

    private int _ids;

    private AlertManager NewManager() => new(() => $"a{++_ids}");

    private static AlertRequest Req(string source, AlertLevel level = AlertLevel.Alert, bool shadow = false) =>
        new(AlertSourceType.Incident, source, level, "r0_intrusion", "Có người vào khu để xe", "cam_2", shadow);

    private static DateTimeOffset At(double s) => T0.AddSeconds(s);

    [Fact]
    public void NewAlert_CreatesAndRings()
    {
        var fx = NewManager().Raise(Req("inc1"), T0);
        Assert.IsType<AlertCreated>(fx[0]);
        Assert.Equal(Sound.Alert, Assert.IsType<PlaySound>(fx[1]).Sound);
    }

    [Fact]
    public void SameSource_IsDeduplicated_AndOnlyUpgrades()
    {
        var m = NewManager();
        m.Raise(Req("inc1", AlertLevel.Notice), T0);
        Assert.Empty(m.Raise(Req("inc1", AlertLevel.Notice), At(1)));

        var up = m.Raise(Req("inc1", AlertLevel.Alert), At(20));
        Assert.Equal(AlertLevel.Alert, Assert.IsType<AlertUpdated>(up[0]).Alert.Level);
        Assert.Single(m.Open);

        Assert.Empty(m.Raise(Req("inc1", AlertLevel.Notice), At(21))); // không hạ mức
    }

    [Fact]
    public void Bell_IsRateLimitedToOncePerTenSeconds_StrongestPendingWins()
    {
        var m = NewManager();
        m.Raise(Req("inc1"), T0);
        var second = m.Raise(Req("inc2", AlertLevel.Notice), At(2));
        var third = m.Raise(Req("inc3"), At(3));
        Assert.DoesNotContain(second, e => e is PlaySound);
        Assert.DoesNotContain(third, e => e is PlaySound);

        Assert.DoesNotContain(m.Tick(At(9)), e => e is PlaySound);
        var played = Assert.Single(m.Tick(At(10)).OfType<PlaySound>());
        Assert.Equal(("a3", Sound.Alert), (played.AlertId, played.Sound));
        Assert.Equal(3, m.Open.Count);
    }

    [Fact]
    public void Unanswered_RemindsOnceAt30s_ThenUnacknowledgedAt2Min_NoFurtherEscalation()
    {
        var m = NewManager();
        m.Raise(Req("inc1"), T0);
        Assert.Empty(m.Tick(At(29)));

        var remind = Assert.Single(m.Tick(At(30)).OfType<PlaySound>());
        Assert.True(remind.Repeat);
        Assert.Empty(m.Tick(At(60)));

        var un = Assert.Single(m.Tick(At(120)).OfType<AlertUpdated>());
        Assert.Equal(AlertStatus.Unacknowledged, un.Alert.Status);
        Assert.Empty(m.Tick(At(600)));
        Assert.Single(m.Open);
    }

    [Fact]
    public void AckStopsReminders_ResolveRecordsLabel_LateResolveAllowed()
    {
        var m = NewManager();
        m.Raise(Req("inc1"), T0);
        m.Acknowledge("a1", At(5));
        Assert.Empty(m.Tick(At(30)));
        Assert.Empty(m.Tick(At(200)));

        var res = Assert.IsType<AlertUpdated>(Assert.Single(m.Resolve("a1", Resolution.Owner, "staff:lan", At(210))));
        Assert.Equal((AlertStatus.Resolved, Resolution.Owner), (res.Alert.Status, res.Alert.Resolution));
        Assert.Empty(m.Open);

        m.Raise(Req("inc2"), At(300));
        m.Tick(At(500)); // unacknowledged
        Assert.Single(m.Resolve("a2", Resolution.FalseDetection, null, At(900)));
    }

    [Fact]
    public void Shadow_RecordsButNeverRings()
    {
        var m = NewManager();
        var fx = m.Raise(Req("inc1", shadow: true), T0);
        var created = Assert.IsType<AlertCreated>(Assert.Single(fx));
        Assert.False(created.Alert.Delivered);
        Assert.DoesNotContain(m.Tick(At(30)), e => e is PlaySound);
    }

    [Fact]
    public void NoticeDingsOnce_NotRepeated()
    {
        var m = NewManager();
        Assert.Equal(Sound.Notice, m.Raise(Req("inc1", AlertLevel.Notice), T0).OfType<PlaySound>().Single().Sound);
        Assert.DoesNotContain(m.Tick(At(30)), e => e is PlaySound);
    }

    [Fact]
    public void ResolvedSource_CanRaiseFreshAlertLater()
    {
        var m = NewManager();
        m.Raise(Req("inc1"), T0);
        m.Resolve("a1", Resolution.Normal, null, At(5));
        Assert.IsType<AlertCreated>(m.Raise(Req("inc1"), At(60))[0]);
    }
}
