using System.Text.Json;
using Apg.Core.Events;
using Microsoft.Extensions.Time.Testing;

namespace Apg.Core.Tests.Events;

public sealed class EventStateCoalescerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 21, 16, 14, 5, TimeSpan.Zero));

    private NvrEvent Ev(EventState state, int channel = 2, NvrEventKind kind = NvrEventKind.Intrusion) =>
        new("nvr-1", channel, kind, state, EventTarget.Human, "1", null, null, _time.GetUtcNow(), default(JsonElement));

    [Fact]
    public void RepeatedActive_EmitsSingleStart_ThenStopAfterQuietPeriod()
    {
        var c = new EventStateCoalescer(_time);

        Assert.Equal(EventState.Start, Assert.Single(c.Observe(Ev(EventState.Pulse))).State);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(c.Observe(Ev(EventState.Pulse)));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(c.Observe(Ev(EventState.Pulse)));

        _time.Advance(TimeSpan.FromSeconds(2.9));
        Assert.Empty(c.Sweep());

        _time.Advance(TimeSpan.FromSeconds(0.1));
        var stop = Assert.Single(c.Sweep());
        Assert.Equal(EventState.Stop, stop.State);
        Assert.Equal(_time.GetUtcNow(), stop.TsReceived);
        Assert.Equal(0, c.OpenCount);
    }

    [Fact]
    public void ExplicitInactive_StopsImmediately_AndOnlyOnce()
    {
        var c = new EventStateCoalescer(_time);
        c.Observe(Ev(EventState.Pulse));

        Assert.Equal(EventState.Stop, Assert.Single(c.Observe(Ev(EventState.Stop))).State);
        Assert.Empty(c.Observe(Ev(EventState.Stop)));
        Assert.Empty(c.Sweep());
    }

    [Fact]
    public void DifferentChannels_AreTrackedSeparately()
    {
        var c = new EventStateCoalescer(_time);
        Assert.Single(c.Observe(Ev(EventState.Pulse, channel: 1)));
        Assert.Single(c.Observe(Ev(EventState.Pulse, channel: 2)));
        Assert.Equal(2, c.OpenCount);
    }

    [Fact]
    public void HeartbeatAndExplicitStart_PassThrough()
    {
        var c = new EventStateCoalescer(_time);
        Assert.Single(c.Observe(Ev(EventState.Pulse, channel: 0, kind: NvrEventKind.Heartbeat)));
        Assert.Single(c.Observe(Ev(EventState.Pulse, channel: 0, kind: NvrEventKind.Heartbeat)));
        Assert.Single(c.Observe(Ev(EventState.Start)));
        Assert.Equal(0, c.OpenCount);
    }

    [Fact]
    public void StopForUnknownInterval_IsDropped()
    {
        var c = new EventStateCoalescer(_time);
        Assert.Empty(c.Observe(Ev(EventState.Stop)));
    }
}
