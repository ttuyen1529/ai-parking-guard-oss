using System.Net.Http.Json;
using Apg.Core.Geometry;
using Apg.Core.Parking;
using Apg.Edge.Engine;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>TUY-124: thẻ cảnh báo lượt rời có ảnh người đến/xe/người dắt, lý do, điểm; phản hồi ở quầy thành nhãn shadow mode.</summary>
public sealed class AlertCardTests
{
    private static string Jpeg(EdgeFactory f, string name)
    {
        var dir = Path.Combine(f.DataDir, "vision", "cam_c", "img");
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, name);
        File.WriteAllBytes(p, [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 0xFF, 0xD9]);
        return p;
    }

    private static async Task<(EdgeFactory F, HttpClient Owner, GuardEngine Engine)> Departure(string depId, DepartureDecision decision)
    {
        var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var engine = f.Services.GetRequiredService<GuardEngine>();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-1);
        var ticket = new Ticket("tkt_c1", 12, "cam_c", null, TicketState.Parked, true, t0.AddMinutes(-30), new Pt(2, 3));
        await engine.OnVisionAsync(new VisionOut("ticket", t0.AddMinutes(-30), "cam_c", Ticket: ticket, Change: "opened"));
        await engine.OnVisionAsync(new VisionOut("image", t0, "cam_c", ImageKind: "arrival_person", OwnerId: "tkt_c1", ImagePath: Jpeg(f, "a.jpg")));
        await engine.OnVisionAsync(new VisionOut("image", t0, "cam_c", ImageKind: "arrival_vehicle", OwnerId: "tkt_c1", ImagePath: Jpeg(f, "v.jpg")));
        var score = new DepartureScore(0.75, decision,
            [new ScoreItem("R1", "R1.taker_mismatch", 0.35, new Dictionary<string, object?> { ["owner_sim"] = 0.2 }), new ScoreItem("R8", "R8.no_door_exit", 0.4, new Dictionary<string, object?>())]);
        await engine.OnVisionAsync(new VisionOut("departure", t0, "cam_c", Ticket: ticket with { State = TicketState.Flagged, Score = score }, DepartureId: depId,
            Departure: new Departure("v1", "exit", t0.AddSeconds(-5), t0, 3), Score: score,
            Features: new DepartureFeatures(0.2, true, false, null, 3, null, true, 30, false)));
        await engine.OnVisionAsync(new VisionOut("image", t0, "cam_c", ImageKind: "taker", OwnerId: depId, ImagePath: Jpeg(f, "t.jpg")));
        await engine.OnVisionAsync(new VisionOut("image", t0, "cam_c", ImageKind: "snapshot", OwnerId: depId, ImagePath: Jpeg(f, "s.jpg")));
        return (f, owner, engine);
    }

    [Fact]
    public async Task Departure_alert_card_has_photos_reasons_score_and_ticket()
    {
        var (f, owner, _) = await Departure("dep_c1", DepartureDecision.Alert);
        using var _f = f;
        var a = (await ReadJson(await owner.GetAsync("/api/v1/alerts?shadow=true")))["items"]!.AsArray()
            .Single(x => x!["code"]!.GetValue<string>() == DepartureAlertBridge.Code)!;
        Assert.Equal("tkt_c1", a["ticket_id"]!.GetValue<string>());
        Assert.NotNull(a["first_outward_at"]);
        Assert.Equal(0.75, a["score"]!.GetValue<double>());
        Assert.Equal("taker_mismatch", a["reasons"]![0]!["code"]!.GetValue<string>()); // web tra reason.{rule}.{code}
        var img = a["images"]!;
        Assert.Equal("crop_person", img["arrival_person"]!["kind"]!.GetValue<string>());
        Assert.Equal("crop_vehicle", img["arrival_vehicle"]!["kind"]!.GetValue<string>());
        Assert.Equal("crop_person", img["taker"]!["kind"]!.GetValue<string>());
        Assert.Single(img["snapshot"]!.AsArray());
        Assert.NotEqual(img["arrival_person"]!["id"]!.GetValue<string>(), img["taker"]!["id"]!.GetValue<string>());

        // Ảnh lúc đến cũng có trên danh sách xe; file tạm đã bị xóa.
        var ticket = (await ReadJson(await owner.GetAsync("/api/v1/tickets/tkt_c1")))["ticket"]!;
        Assert.NotNull(ticket["vehicle_image"]);
        Assert.NotNull(ticket["owner_image"]);
        Assert.Empty(Directory.GetFiles(Path.Combine(f.DataDir, "vision", "cam_c", "img")));

        // Ảnh tải được qua URL ký.
        var url = img["taker"]!["url"]!.GetValue<string>();
        var bytes = await owner.GetByteArrayAsync(url);
        Assert.Equal(0xFF, bytes[0]);
    }

    [Theory]
    [InlineData("owner", "legit")]
    [InlineData("false_detection", "not_departure")]
    [InlineData("theft", "theft")]
    [InlineData("suspicious_checked", null)]
    public async Task Counter_feedback_becomes_a_shadow_label(string resolution, string? label)
    {
        var (f, owner, _) = await Departure("dep_c2", DepartureDecision.Alert);
        using var _f = f;
        var alertId = (await ReadJson(await owner.GetAsync("/api/v1/alerts?shadow=true")))["items"]!.AsArray()
            .Single(x => x!["code"]!.GetValue<string>() == DepartureAlertBridge.Code)!["id"]!.GetValue<string>();
        await ReadJson(await owner.PostAsJsonAsync($"/api/v1/alerts/{alertId}/resolve", new { resolution }));

        var queue = (await ReadJson(await owner.GetAsync("/api/v1/review/queue?status=all")))["items"]!.AsArray();
        if (label is null)
        {
            Assert.Empty(queue);
            return;
        }

        var s = Assert.Single(queue)!;
        Assert.Equal("dep_c2", s["departure_id"]!.GetValue<string>());
        Assert.Equal("alerted", s["reason"]!.GetValue<string>());
        Assert.Equal(label, s["label"]!.GetValue<string>());
        Assert.Equal("quầy", s["notes"]!.GetValue<string>());
    }
}
