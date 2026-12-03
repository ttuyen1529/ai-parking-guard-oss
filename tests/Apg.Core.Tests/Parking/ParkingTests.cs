using Apg.Core.Geometry;
using Apg.Core.Parking;

namespace Apg.Core.Tests.Parking;

public sealed class SlotTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 10, 0, 0, TimeSpan.FromHours(7));

    private static SlotObservation O(double s, SlotEvidence e, double? still = null) => new("A1", T0.AddSeconds(s), e, still);

    [Fact]
    public void UnknownToOccupied_After5Of8Plus_ThenVacatingAndEmptyAfter8s()
    {
        var t = new SlotTracker("A1");
        SlotChange? c = null;
        for (var i = 0; i < 5; i++)
        {
            c = t.Observe(O(i, SlotEvidence.Vehicle, still: i)) ?? c;
        }

        Assert.Equal(SlotState.Occupied, t.State);
        Assert.Equal(SlotState.Unknown, c!.From);

        for (var i = 5; i < 9; i++)
        {
            t.Observe(O(i, SlotEvidence.Empty));
        }

        Assert.Equal(SlotState.Vacating, t.State);
        Assert.Null(t.Advance(T0.AddSeconds(11)));
        Assert.Equal(SlotState.Empty, t.Advance(T0.AddSeconds(12))!.To); // 8 s sau "+" cuối (4 s)
    }

    [Fact]
    public void Vacating_BackToOccupied_WhenVehicleSeenAgain()
    {
        var t = new SlotTracker("A1");
        for (var i = 0; i < 5; i++)
        {
            t.Observe(O(i, SlotEvidence.Vehicle, still: 10));
        }

        for (var i = 5; i < 9; i++)
        {
            t.Observe(O(i, SlotEvidence.Empty));
        }

        Assert.Equal(SlotState.Occupied, t.Observe(O(10, SlotEvidence.Vehicle, still: 10))!.To);
    }

    [Fact]
    public void Empty_ToOccupied_RequiresVehicleStill5s()
    {
        var t = new SlotTracker("A1");
        for (var i = 0; i < 6; i++)
        {
            t.Observe(O(i, SlotEvidence.Empty));
        }

        Assert.Equal(SlotState.Empty, t.State);
        for (var i = 6; i < 12; i++)
        {
            t.Observe(O(i, SlotEvidence.Vehicle, still: i - 8));
        }

        Assert.Equal(SlotState.Empty, t.State); // xe chưa đứng yên đủ 5 s
        t.Observe(O(13, SlotEvidence.Vehicle, still: 5));
        Assert.Equal(SlotState.Occupied, t.State);
    }

    [Fact]
    public void LongOcclusion_MakesUnknown()
    {
        var t = new SlotTracker("A1");
        for (var i = 0; i < 5; i++)
        {
            t.Observe(O(i, SlotEvidence.Vehicle, still: 10));
        }

        for (var i = 5; i <= 25; i++)
        {
            t.Observe(O(i, SlotEvidence.Occluded));
        }

        Assert.Equal(SlotState.Occupied, t.State);
        t.Observe(O(26, SlotEvidence.Occluded));
        Assert.Equal(SlotState.Unknown, t.State);
    }
}

public sealed class DepartureDetectorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 10, 0, 0, TimeSpan.FromHours(7));

    // Vạch ra ngang ở y = 5 m, vẽ từ trái sang phải; "ra ngoài" là phía y lớn hơn (pháp tuyến (-dy, dx) = (0, 1)).
    private static readonly ExitLine Exit = new("exit1", new Pt(0, 5), new Pt(6, 5), OutIsRight: true);

    private static Departure? Run(DepartureDetector d, string id, IEnumerable<(double S, double X, double Y)> path)
    {
        Departure? r = null;
        foreach (var (s, x, y) in path)
        {
            r = d.Update(id, new TrackPoint(T0.AddSeconds(s), new Pt(x, y))) ?? r;
        }

        return r;
    }

    [Fact]
    public void WalkingOutSteadily_IsDeparture_WithFirstOutTime()
    {
        Assert.Equal(new Pt(0, 1), Exit.OutNormal);
        // Đứng yên 3 s ở (3, 1), rồi đi ra 1 m/s.
        var path = Enumerable.Range(0, 6).Select(i => (i * 0.5, 3.0, 1.0))
            .Concat(Enumerable.Range(1, 12).Select(i => (3 + (i * 0.5), 3.0, 1 + (i * 0.5))));
        var dep = Run(new DepartureDetector([Exit]), "trk1", path);

        Assert.NotNull(dep);
        Assert.Equal("exit1", dep.ExitLineId);
        Assert.InRange((dep.FirstOutAt - T0).TotalSeconds, 2.4, 3.6);
        Assert.True(dep.DistanceFromStartM >= 4);
    }

    [Fact]
    public void ShortShuffle_OrWrongDirection_IsNotDeparture()
    {
        var d = new DepartureDetector([Exit]);
        // Xê dịch 1 m trong bãi.
        Assert.Null(Run(d, "a", [(0, 3, 1), (1, 3, 1.5), (2, 3, 2)]));
        // Đi vào từ ngoài đường.
        Assert.Null(Run(d, "b", Enumerable.Range(0, 12).Select(i => (i * 0.5, 2.0, 9 - (i * 0.5)))));
        // Vượt vạch nhưng ngoài đoạn vạch (đi qua khoảng x = 8).
        Assert.Null(Run(d, "c", Enumerable.Range(0, 12).Select(i => (i * 0.5, 8.0, 1 + (i * 0.6)))));
    }

    [Fact]
    public void TooFastJump_WithoutSustainedMotion_IsNotDeparture()
    {
        // Nhảy vị trí (tracker đổi ID nhầm) qua vạch trong 0,5 s.
        Assert.Null(Run(new DepartureDetector([Exit]), "x", [(0, 3, 1), (0.5, 3, 6)]));
    }
}

public sealed class DepartureScorerTests
{
    private static readonly DepartureScorer S = new();

    private static DepartureFeatures F(double? sim = 0.8, bool armed = false, double? door = 20, double walked = 0, double? ridden = 2, bool staff = false, double dwell = 30) =>
        new(sim, OwnerKnown: sim is not null, TakerIsStaff: staff, RiddenWithinS: ridden, WalkedDistanceM: walked,
            DoorExitBeforeS: door, DoorCameraHealthy: true, DwellMin: dwell, Armed: armed);

    [Fact]
    public void OwnerLeavingNormally_IsSilent()
    {
        var r = S.Score(F());
        Assert.Equal(DepartureDecision.Silent, r.Decision);
        Assert.Equal(0, r.Score);
        Assert.Contains(r.Reasons, x => x.Code == "R1.taker_match");
    }

    [Fact]
    public void StrangerAndNobodyLeftShop_IsAlert_WithReasons()
    {
        var r = S.Score(F(sim: 0.2, door: null));
        Assert.Equal(DepartureDecision.Alert, r.Decision);
        Assert.Equal(0.85, r.Score);
        Assert.Equal(["R1.taker_mismatch", "R8.no_door_exit"], r.Reasons.Select(x => x.Code));
    }

    [Fact]
    public void GrayZone_IsNotice()
    {
        var r = S.Score(F(sim: 0.5, door: null));
        Assert.Equal(DepartureDecision.Notice, r.Decision); // 0,2 + 0,4 = 0,6
    }

    [Fact]
    public void AfterHours_MultipliesAndCanBeCritical()
    {
        var r = S.Score(F(sim: 0.2, door: null, armed: true));
        Assert.Equal(DepartureDecision.Critical, r.Decision);
        Assert.Equal(1, r.Score);
        Assert.Contains(r.Reasons, x => x.Rule == "R5");
    }

    [Fact]
    public void WalkedOutAlone_NeverAlertsByItself()
    {
        // Chủ không rõ (+0,1) + dắt bộ (+0,15) + có người ra cửa (-0,2): R6 không được tự đẩy lên ngưỡng.
        var r = S.Score(F(sim: null, door: 30, walked: 12, ridden: null, armed: true));
        Assert.Equal(DepartureDecision.Silent, r.Decision);
        Assert.Contains(r.Reasons, x => x.Code == "R6.walked_out");
    }

    [Fact]
    public void Staff_And_ShortDwell()
    {
        Assert.Equal(DepartureDecision.Silent, S.Score(F(sim: 0.1, door: null, staff: true)).Decision);
        // Khách mua mang đi (< 3 phút) bỏ qua R8.
        Assert.DoesNotContain(S.Score(F(sim: 0.1, door: null, dwell: 2)).Reasons, x => x.Rule == "R8");
    }

    [Fact]
    public void StaffMode_CapsAtNotice()
    {
        var f = F(sim: 0.2, door: null) with { StaffMode = true, TakerIsStaff = false };
        Assert.Equal(DepartureDecision.Silent, S.Score(f).Decision); // xếp xe được coi như nhân viên dắt
    }
}
