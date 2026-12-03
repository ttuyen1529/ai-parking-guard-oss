using Apg.Core.Schedule;

namespace Apg.Core.Tests.Schedule;

public sealed class ScheduleTests
{
    // 23/11/2026 là Thứ Hai.
    private static DateTimeOffset Vn(int day, int h, int m = 0) => new(2026, 11, day, h, m, 0, TimeSpan.FromHours(7));

    private static ShopSchedule Daily(TimeOnly open, TimeOnly close, IEnumerable<DayOverride>? ex = null) =>
        new(Enumerable.Range(0, 7).Select(d => new WeeklyWindow(d, open, close)), ex);

    [Theory]
    [InlineData(6, 59, false)]
    [InlineData(7, 0, true)]
    [InlineData(21, 59, true)]
    [InlineData(22, 0, false)]
    public void NormalDay_OpenBetweenOpenAndClose(int h, int m, bool open) =>
        Assert.Equal(open, Daily(new(7, 0), new(22, 0)).IsOpen(Vn(23, h, m)));

    [Fact]
    public void OvernightWindow_SpansIntoNextDay()
    {
        var s = Daily(new(18, 0), new(2, 0)); // quán nhậu 18:00–02:00
        Assert.True(s.IsOpen(Vn(23, 23, 30)));
        Assert.True(s.IsOpen(Vn(24, 1, 59)));
        Assert.False(s.IsOpen(Vn(24, 2, 0)));
        Assert.False(s.IsOpen(Vn(24, 12, 0)));
    }

    [Fact]
    public void WeekdayMapping_MondayIsZero()
    {
        var s = new ShopSchedule([new WeeklyWindow(0, new(7, 0), new(22, 0))]); // chỉ mở Thứ Hai
        Assert.True(s.IsOpen(Vn(23, 10)));
        Assert.False(s.IsOpen(Vn(24, 10)));
        Assert.False(s.IsOpen(Vn(22, 10))); // Chủ Nhật
    }

    [Fact]
    public void Overrides_ClosedDayAndEarlyClose()
    {
        var s = Daily(new(7, 0), new(22, 0),
        [
            new DayOverride(new DateOnly(2026, 11, 24), DayOverrideKind.Closed),
            new DayOverride(new DateOnly(2026, 11, 25), DayOverrideKind.Custom, new(7, 0), new(17, 0)),
        ]);
        Assert.False(s.IsOpen(Vn(24, 10)));
        Assert.True(s.IsOpen(Vn(25, 16, 59)));
        Assert.False(s.IsOpen(Vn(25, 17, 0)));
    }

    [Fact]
    public void ConvertsFromUtc()
    {
        var s = Daily(new(7, 0), new(22, 0));
        Assert.True(s.IsOpen(new DateTimeOffset(2026, 11, 23, 0, 30, 0, TimeSpan.Zero))); // 07:30 giờ VN
        Assert.False(s.IsOpen(new DateTimeOffset(2026, 11, 23, 15, 30, 0, TimeSpan.Zero))); // 22:30 giờ VN
    }

    [Fact]
    public void Armed_FollowsScheduleRoleAndSwitches()
    {
        var s = Daily(new(7, 0), new(22, 0));
        var site = new SiteMonitoring();
        Assert.True(Armed.IsArmed(s, site, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 23)));
        Assert.False(Armed.IsArmed(s, site, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 10)));
        Assert.False(Armed.IsArmed(s, site, CameraRole.Indoor, ArmedPolicy.Schedule, Vn(23, 23)));
        Assert.True(Armed.IsArmed(s, site, CameraRole.Entrance, ArmedPolicy.Always, Vn(23, 10)));
        Assert.False(Armed.IsArmed(s, site, CameraRole.Parking, ArmedPolicy.Never, Vn(23, 23)));

        Assert.True(Armed.IsArmed(s, site with { UnattendedUntil = Vn(23, 11) }, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 10)));
        Assert.False(Armed.IsArmed(s, site with { PauseUntil = Vn(23, 23, 30) }, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 23)));
        Assert.False(Armed.IsArmed(s, site with { MonitoringEnabled = false }, CameraRole.Parking, ArmedPolicy.Always, Vn(23, 23)));
    }

    [Fact]
    public void NextChange_FindsScheduleAndOverrideBoundaries()
    {
        var s = Daily(new(7, 0), new(22, 0));
        var site = new SiteMonitoring();
        Assert.Equal(Vn(23, 22), Armed.NextChange(s, site, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 10)));
        Assert.Equal(Vn(24, 7), Armed.NextChange(s, site, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 23)));
        Assert.Equal(Vn(23, 10, 30), Armed.NextChange(s, site with { UnattendedUntil = Vn(23, 10, 30) }, CameraRole.Parking, ArmedPolicy.Schedule, Vn(23, 10)));
        Assert.Null(Armed.NextChange(s, site, CameraRole.Parking, ArmedPolicy.Always, Vn(23, 10)));
    }
}
