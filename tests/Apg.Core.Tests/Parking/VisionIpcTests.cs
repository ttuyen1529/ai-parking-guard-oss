using Apg.Core.Geometry;
using Apg.Core.Parking;

namespace Apg.Core.Tests.Parking;

public sealed class VisionIpcTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 23, 9, 30, 0, TimeSpan.FromHours(7));

    [Fact]
    public void Departure_round_trips_through_json_line()
    {
        var ticket = new Ticket("tkt_1", 7, "cam_1", "zon_a1", TicketState.Flagged, true, T.AddMinutes(-20), new Pt(4.9, 3.6));
        var score = new DepartureScore(0.6, DepartureDecision.Notice,
            [new ScoreItem("R8", "R8.no_door_exit", 0.4, new Dictionary<string, object?> { ["window_s"] = 90 })]);
        var ds = new DepartureScored(T, "dep_1", new Departure("v3", "exit_1", T.AddSeconds(-4), T, 3.2), ticket,
            new DepartureFeatures(0.59, true, false, null, 2.5, null, true, 20, false), score);

        var line = VisionIpc.Write(Assert.Single(VisionOut.From("cam_1", ds)));
        Assert.DoesNotContain('\n', line);
        Assert.Contains("\"type\":\"departure\"", line, StringComparison.Ordinal);
        Assert.Contains("\"decision\":\"notice\"", line, StringComparison.Ordinal);

        var back = VisionIpc.Read<VisionOut>(line)!;
        Assert.Equal("dep_1", back.DepartureId);
        Assert.Equal(ticket with { }, back.Ticket! with { Score = null });
        Assert.Equal(DepartureDecision.Notice, back.Score!.Decision);
        Assert.Equal("R8.no_door_exit", Assert.Single(back.Score.Reasons).Code);
        Assert.Equal(0.59, back.Features!.OwnerSim);
        Assert.Equal(T.AddSeconds(-4), back.Departure!.FirstOutAt);
    }

    [Fact]
    public void Ticket_and_slot_changes_map_to_types()
    {
        var t = new Ticket("tkt_2", 1, "cam_1", "zon_a1", TicketState.Parked, false, T, new Pt(1, 1));
        Assert.Equal("opened", VisionOut.From("cam_1", new TicketChanged(T, new TicketOpened(t))).Single().Change);
        Assert.Equal("closed", VisionOut.From("cam_1", new TicketChanged(T, new TicketClosed(t))).Single().Change);
        var slot = VisionOut.From("cam_1", new SlotChanged(T, new SlotChange("zon_a1", SlotState.Empty, SlotState.Occupied, T))).Single();
        Assert.Equal("slot", slot.Type);
        Assert.Equal(SlotState.Occupied, VisionIpc.Read<VisionOut>(VisionIpc.Write(slot))!.Slot!.To);
    }

    [Fact]
    public void Control_messages_parse_and_ignore_unknown_fields()
    {
        var m = VisionIpc.Read<VisionIn>("{\"type\":\"state\",\"armed\":true,\"next_ticket_no\":12,\"future\":1}")!;
        Assert.Equal("state", m.Type);
        Assert.True(m.Armed);
        Assert.Equal(12, m.NextTicketNo);
        Assert.Null(m.StaffMode);
    }

    [Fact]
    public void Ticket_numbering_resumes_within_the_business_day()
    {
        var book = new TicketBook(() => Guid.NewGuid().ToString("n"));
        book.ResumeNumbering(42, T);
        var opened = book.OnSlotOccupied("cam_1", "A1", new Pt(0, 0), T.AddMinutes(1), ownerKnown: false);
        Assert.Equal(42, opened!.Ticket.DisplayNo);
    }

    [Fact]
    public void External_door_exit_is_debounced_and_consumable()
    {
        var ledger = new DoorExitLedger(() => Guid.NewGuid().ToString("n"));
        Assert.NotNull(ledger.AddExternal("cam_door", T, "nvr"));
        Assert.Null(ledger.AddExternal("cam_door", T.AddSeconds(1), "nvr"));
        Assert.Equal(30, ledger.Consume(T.AddSeconds(30), "dep_1"));
    }
}
