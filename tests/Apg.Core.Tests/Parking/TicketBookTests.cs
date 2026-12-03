using Apg.Core.Alerts;
using Apg.Core.Geometry;
using Apg.Core.Parking;

namespace Apg.Core.Tests.Parking;

public sealed class TicketBookTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 10, 0, 0, TimeSpan.FromHours(7));
    private int _ids;

    private TicketBook New() => new(() => $"tkt{++_ids}");

    [Fact]
    public void OpenNumbersAndSilentDeparture()
    {
        var b = New();
        var a = Assert.IsType<TicketOpened>(b.OnSlotOccupied("cam", "A1", new Pt(1, 1), T0, true)).Ticket;
        var c = Assert.IsType<TicketOpened>(b.OnSlotOccupied("cam", "A2", new Pt(2, 1), T0, true)).Ticket;
        Assert.Equal((1, 2), (a.DisplayNo, c.DisplayNo));
        Assert.Null(b.OnSlotOccupied("cam", "A1", new Pt(1, 1), T0.AddSeconds(5), true)); // đã có vé

        b.OnSlotVacated("A1", T0.AddMinutes(30));
        Assert.Equal(a.Id, b.Match(new Pt(1.5, 1.2))!.Id);
        var closed = Assert.IsType<TicketClosed>(b.OnDeparture(a.Id, new DepartureScorer().Score(
            new DepartureFeatures(0.9, true, false, 1, 0, 10, true, 30, false)), T0.AddMinutes(30)));
        Assert.Equal(CloseReason.LeftNormal, closed.Ticket.CloseReason);
        Assert.Single(b.Open);
    }

    [Fact]
    public void VacatedWithoutDeparture_BecomesLost_ThenReappearsOrClosesAtDayEnd()
    {
        var b = New();
        var t = ((TicketOpened)b.OnSlotOccupied("cam", "A1", new Pt(1, 1), T0, false)!).Ticket;
        b.OnSlotVacated("A1", T0.AddMinutes(10));
        Assert.Empty(b.Tick(T0.AddMinutes(10).AddSeconds(59)));
        Assert.Equal(TicketState.Lost, Assert.IsType<TicketUpdated>(Assert.Single(b.Tick(T0.AddMinutes(11)))).Ticket.State);

        // Xe được xếp lại sang ô bên cạnh (≤ 2 m): nhận lại vé cũ, không mở vé mới.
        var back = Assert.IsType<TicketUpdated>(b.OnSlotOccupied("cam", "A2", new Pt(2.5, 1), T0.AddMinutes(12), false));
        Assert.Equal((t.Id, TicketState.Parked, "A2"), (back.Ticket.Id, back.Ticket.State, back.Ticket.SlotId));

        b.OnSlotVacated("A2", T0.AddHours(2));
        b.Tick(T0.AddHours(2).AddMinutes(2));
        var end = b.Tick(new DateTimeOffset(2026, 11, 23, 4, 0, 1, TimeSpan.FromHours(7)));
        Assert.Equal(CloseReason.DayEnd, Assert.IsType<TicketClosed>(Assert.Single(end)).Ticket.CloseReason);
        Assert.Equal(1, ((TicketOpened)b.OnSlotOccupied("cam", "B1", new Pt(9, 9), new DateTimeOffset(2026, 11, 23, 7, 0, 0, TimeSpan.FromHours(7)), true)!).Ticket.DisplayNo);
    }

    [Fact]
    public void SuspiciousDeparture_FlagsTicket_AndBridgesToAlert()
    {
        var b = New();
        var t = ((TicketOpened)b.OnSlotOccupied("cam", "A1", new Pt(1, 1), T0, true)!).Ticket;
        var score = new DepartureScorer().Score(new DepartureFeatures(0.2, true, false, 2, 0, null, true, 40, false));
        var flagged = Assert.IsType<TicketUpdated>(b.OnDeparture(t.Id, score, T0.AddMinutes(40))).Ticket;
        Assert.Equal(TicketState.Flagged, flagged.State);

        var req = DepartureAlertBridge.ToAlert("dep1", flagged, score, "cam", shadow: false);
        Assert.NotNull(req);
        Assert.Equal((AlertSourceType.Departure, AlertLevel.Alert), (req.SourceType, req.Level));
        Assert.Equal("Kiểm tra xe 001: người dắt xe không giống người đã đến", req.Title);
        Assert.Equal(CloseReason.LeftFlagged, b.Resolve(t.Id, T0.AddMinutes(41))!.Ticket.CloseReason);
    }

    [Fact]
    public void StaffMode_PausesLostTimer_AndReclaimsTicketFarther()
    {
        // TUY-123: nhân viên dắt xe từ A1 sang ô cách 8 m trong lúc bật chế độ xếp xe.
        var b = New();
        var t = ((TicketOpened)b.OnSlotOccupied("cam", "A1", new Pt(1, 1), T0, true)!).Ticket;
        b.StaffMode = true;
        b.OnSlotVacated("A1", T0.AddMinutes(10));
        Assert.Empty(b.Tick(T0.AddMinutes(12))); // quá 60 s nhưng đang xếp xe: chưa lost
        var back = Assert.IsType<TicketUpdated>(b.OnSlotOccupied("cam", "B4", new Pt(9, 1), T0.AddMinutes(12), true)).Ticket;
        Assert.Equal((t.Id, "B4", TicketState.Parked), (back.Id, back.SlotId, back.State));
        Assert.Single(b.Open);

        // Tắt chế độ: đồng hồ lost tính lại từ lúc tắt, bán kính về 2 m.
        b.OnSlotVacated("B4", T0.AddMinutes(20));
        b.Tick(T0.AddMinutes(21)); // vẫn đang xếp xe
        b.StaffMode = false;
        Assert.Empty(b.Tick(T0.AddMinutes(21).AddSeconds(59)));
        Assert.Equal(TicketState.Lost, Assert.IsType<TicketUpdated>(Assert.Single(b.Tick(T0.AddMinutes(22)))).Ticket.State);
        Assert.IsType<TicketOpened>(b.OnSlotOccupied("cam", "C1", new Pt(1, 1), T0.AddMinutes(23), true)); // cách 8 m: vé mới
    }
}
