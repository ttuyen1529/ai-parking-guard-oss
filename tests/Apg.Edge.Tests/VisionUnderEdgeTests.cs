extern alias fakenvr;

using System.Net;
using System.Net.Http.Json;
using Apg.Core.Geometry;
using Apg.Core.Parking;
using Apg.Edge.Api;
using Apg.Edge.Engine;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>TUY-115: apg-edge nhận tin của apg-vision (lưu vé, lượt rời, cảnh báo shadow) và dựng layout cho tiến trình con.</summary>
public sealed class VisionUnderEdgeTests
{
    [Fact]
    public async Task VisionMessages_PersistTicketDepartureAndShadowAlert()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var engine = f.Services.GetRequiredService<GuardEngine>();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-5);
        var ticket = new Ticket("tkt_v1", 3, "cam_v", null, TicketState.Parked, true, t0, new Pt(4.9, 3.6));

        await engine.OnVisionAsync(new VisionOut("ticket", t0, "cam_v", Ticket: ticket, Change: "opened"));
        var listed = (await ReadJson(await owner.GetAsync("/api/v1/tickets")))["items"]!.AsArray();
        Assert.Equal("parked", Assert.Single(listed)!["state"]!.GetValue<string>());

        var score = new DepartureScore(0.75, DepartureDecision.Alert,
            [new ScoreItem("R1", "R1.taker_mismatch", 0.35, new Dictionary<string, object?>()), new ScoreItem("R8", "R8.no_door_exit", 0.4, new Dictionary<string, object?>())]);
        var flagged = ticket with { State = TicketState.Flagged, Score = score };
        await engine.OnVisionAsync(new VisionOut("departure", t0.AddMinutes(3), "cam_v", Ticket: flagged, DepartureId: "dep_v1",
            Departure: new Departure("v1", "exit", t0.AddMinutes(3).AddSeconds(-4), t0.AddMinutes(3), 3), Score: score,
            Features: new DepartureFeatures(0.2, true, false, null, 3, null, true, 3, false), Lighting: "ir"));
        await engine.OnVisionAsync(new VisionOut("door_exit", t0, "cam_v", DoorExit: new DoorExit("dx_v1", "cam_v", t0, "tracker")));

        var detail = await ReadJson(await owner.GetAsync("/api/v1/tickets/tkt_v1"));
        Assert.Equal("flagged", detail["ticket"]!["state"]!.GetValue<string>());
        Assert.Equal("alert", detail["departure"]!["decision"]!.GetValue<string>());
        Assert.True(detail["departure"]!["shadow"]!.GetValue<bool>()); // vision.live chưa bật: shadow
        using (var c = f.Services.GetRequiredService<Apg.Edge.Db.Database>().Open())
        {
            Assert.Equal("ir", Dapper.SqlMapper.ExecuteScalar<string>(c, "SELECT lighting FROM departure WHERE id = 'dep_v1'")); // chỉ số shadow tách day/ir
        }

        var alert = Assert.Single((await ReadJson(await owner.GetAsync("/api/v1/alerts?shadow=true")))["items"]!.AsArray(),
            a => a!["code"]!.GetValue<string>() == DepartureAlertBridge.Code)!;
        Assert.Equal("alert", alert["level"]!.GetValue<string>());
        Assert.Contains("003", alert["title"]!.GetValue<string>(), StringComparison.Ordinal);

        // Tin hỏng không làm sập vòng engine.
        await engine.OnVisionAsync(new VisionOut("departure", t0, "cam_v", DepartureId: "dep_bad", Ticket: ticket with { Id = "tkt_missing" }));
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/health")).StatusCode);
    }

    [Fact]
    public void Layout_UsesZoneIdsAndGroundPoints_AndParsesAsCameraLayout()
    {
        var zones = new[]
        {
            new ZoneDto("zon_a1", "cam_v", "slot", "A1", [[0.4, 0.4]], [[4.3, 3.0], [5.7, 3.0], [5.7, 4.3], [4.3, 4.3]], null, null, 0),
            new ZoneDto("zon_ex", "cam_v", "exit_line", "Lối ra", [[0, 0]], [[10, 0.2], [0, 0.2]], "right", null, null),
            new ZoneDto("zon_door", "cam_v", "door_line", "Cửa", [[0, 0]], [[0.5, 0], [0.5, 6]], "left", null, null),
            new ZoneDto("zon_raw", "cam_v", "slot", "B1", [[0.1, 0.1]], null, null, null, 1), // chưa có toạ độ mét: bỏ
            new ZoneDto("zon_pm", "cam_v", "privacy_mask", "Nhà bên", [[0, 0], [0.3, 0], [0.3, 0.4]], null, null, null, null),
        };
        var json = VisionSupervisor.BuildLayout("cam_v", [1, 0, 0, 0, 1, 0, 0, 0, 1], zones,
            [new DoorRule("cam_door", "1", Core.Events.LineDirection.AToB)]);
        var layout = Core.Replay.ScenarioRunner.ParseLayout(System.Text.Json.JsonDocument.Parse(json.ToJsonString()).RootElement);
        Assert.Equal("cam_v", layout.CameraId);
        Assert.Equal("zon_a1", Assert.Single(layout.Slots).SlotId);
        Assert.Equal(4, layout.Slots[0].Polygon.Count);
        Assert.Equal("zon_ex", Assert.Single(layout.Exits).Id);
        Assert.Equal("zon_door", Assert.Single(layout.DoorLines).Id);
        Assert.Equal(Core.Events.LineDirection.AToB, Assert.Single(layout.DoorRules).OutDirection);
        Assert.Equal(9, json["homography"]!.AsArray().Count);
        var pm = Assert.Single(json["privacy_masks"]!.AsArray())!.AsArray();
        Assert.Equal(3, pm.Count);
        Assert.Equal(0.3, pm[1]![0]!.GetValue<double>());
    }

    [Fact]
    public async Task Camera_StreamUrl_RejectsCredentials_AndCanBeCleared()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var uri = new Uri(nvr.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First());
        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices", new { vendor = "hikvision", host = uri.Host, http_port = uri.Port, username = "apg", password = "x" }));
        var cam = dev["cameras"]![0]!["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PatchAsJsonAsync($"/api/v1/cameras/{cam}", new { stream_url = "rtsp://admin:123@10.0.0.5:554/Streaming/Channels/102" })).StatusCode);
        var ok = await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/cameras/{cam}", new { stream_url = "rtsp://10.0.0.5:554/Streaming/Channels/102", ai_enabled = true }));
        Assert.Equal("rtsp://10.0.0.5:554/Streaming/Channels/102", ok["stream_url"]!.GetValue<string>());
        var cleared = await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/cameras/{cam}", new { stream_url = "" }));
        Assert.Null(cleared["stream_url"]);

        // Chưa hiệu chỉnh, chưa phải camera bãi xe: không chạy apg-vision.
        Assert.Empty(f.Services.GetRequiredService<VisionSupervisor>().Desired());
    }
}
