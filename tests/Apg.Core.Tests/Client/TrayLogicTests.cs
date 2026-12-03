using Apg.Core.Client;
using Microsoft.Extensions.Time.Testing;

namespace Apg.Core.Tests.Client;

public sealed class TrayLogicTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 22, 16, 0, 0, TimeSpan.Zero));

    [Fact]
    public void SoundAndAlertMessages_MapToActions_ShadowIsSilent()
    {
        var t = new TrayLogic(_time);
        Assert.Equal(TraySound.Alert, Assert.IsType<PlayTraySound>(Assert.Single(t.OnMessage("""{"seq":1,"type":"sound.play","ts":"x","data":{"sound":"alert","alert_id":"a1","repeat":0}}"""))).Sound);
        Assert.Equal(TraySound.Notice, Assert.IsType<PlayTraySound>(Assert.Single(t.OnMessage("""{"seq":2,"type":"sound.play","data":{"sound":"notice"}}"""))).Sound);

        var toast = Assert.IsType<ShowToast>(Assert.Single(t.OnMessage("""{"seq":3,"type":"alert.created","data":{"id":"a1","title":"Có người vào khu để xe lúc 23:14","shadow":false}}""")));
        Assert.StartsWith("Có người", toast.Title, StringComparison.Ordinal);
        Assert.Equal("a1", t.LatestAlertId);

        Assert.Empty(t.OnMessage("""{"seq":4,"type":"alert.created","data":{"id":"a2","title":"x","shadow":true}}"""));
        Assert.Empty(t.OnMessage("""{"seq":5,"type":"alert.updated","data":{"id":"a1","status":"acknowledged"}}"""));
        Assert.Null(t.LatestAlertId);
        Assert.Empty(t.OnMessage("không phải json"));
    }

    [Fact]
    public void ServiceDown_AlarmsAfter10s_RepeatsEvery30s_ClearsOnReconnect()
    {
        var t = new TrayLogic(_time);
        t.OnConnected();
        t.OnDisconnected();
        _time.Advance(TimeSpan.FromSeconds(9));
        Assert.Empty(t.Tick());

        _time.Advance(TimeSpan.FromSeconds(1));
        var first = t.Tick();
        Assert.Contains(first, a => a is PlayTraySound { Sound: TraySound.ServiceDown });
        Assert.Contains(first, a => a is ShowToast);
        Assert.True(t.Down);

        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.Empty(t.Tick());
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.IsType<PlayTraySound>(Assert.Single(t.Tick()));

        var back = t.OnConnected();
        Assert.Contains(back, a => a is ShowToast { Title: "Đã kết nối lại" });
        Assert.False(t.Down);
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(t.Tick());
    }

    [Theory]
    [InlineData(TraySound.Notice)]
    [InlineData(TraySound.Alert)]
    [InlineData(TraySound.SystemError)]
    [InlineData(TraySound.ServiceDown)]
    public void Tones_AreValidWav(TraySound s)
    {
        var wav = Tones.Wav(s);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal("WAVE"u8.ToArray(), wav[8..12]);
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.True(wav.Length > 2000);
    }
}
