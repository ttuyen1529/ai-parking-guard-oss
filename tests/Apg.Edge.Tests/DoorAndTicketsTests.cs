extern alias fakenvr;

using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Apg.Edge.Db;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

public sealed class DoorAndTicketsTests
{
    [Fact]
    public async Task DoorCamera_NvrLineCrossOut_IsRecordedAsDoorExit_InIsNot_SlotsAndTicketsApiWork()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(
            ["--urls", "http://127.0.0.1:0", "--dahua_fixture", "synthetic-attach-door.txt"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var nvrUri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var t0 = DateTimeOffset.UtcNow;
        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices",
            new { vendor = "dahua", host = nvrUri.Host, http_port = nvrUri.Port, username = "apg", password = "x", channels = 2 }));
        var door = dev["cameras"]![0]!["id"]!.GetValue<string>();
        var lot = dev["cameras"]![1]!["id"]!.GetValue<string>();
        await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/cameras/{door}", new { role = "door" }));
        await ReadJson<JsonArray>(await owner.PutAsJsonAsync($"/api/v1/cameras/{door}/zones", new
        {
            zones = new object[]
            {
                new { kind = "door_line", label = "Cửa chính", points_img = new[] { new[] { 0.3, 0.8 }, new[] { 0.7, 0.8 } }, out_direction = "right", nvr_rule_id = "4", nvr_out_direction = "a_to_b" },
            },
        }));
        await ReadJson<JsonArray>(await owner.PutAsJsonAsync($"/api/v1/cameras/{lot}/zones", new
        {
            zones = new object[]
            {
                new { kind = "slot", label = "A1", points_img = new[] { new[] { 0.1, 0.5 }, new[] { 0.3, 0.5 }, new[] { 0.3, 0.9 }, new[] { 0.1, 0.9 } }, depth_order = 0 },
            },
        }));

        // Fixture lặp mỗi 5 s, mỗi vòng một người ra và một người vào. Trong 7 s thấy 1–2 vòng: nếu đếm nhầm
        // người vào thì sẽ ra 2–4 lần, nếu không đếm được gì thì 0.
        await Task.Delay(TimeSpan.FromSeconds(7));
        var store = f.Services.GetRequiredService<TicketStore>();
        Assert.InRange(store.DoorExitsSince(t0), 1, 2);

        var slots = await ReadJson<JsonArray>(await owner.GetAsync("/api/v1/slots"));
        var slot = Assert.Single(slots)!;
        Assert.Equal(("A1", "unknown"), (slot["label"]!.GetValue<string>(), slot["state"]!.GetValue<string>()));
        Assert.Empty((await ReadJson(await owner.GetAsync("/api/v1/tickets")))["items"]!.AsArray());
        Assert.Single((await ReadJson(await owner.GetAsync("/api/v1/counter/snapshot")))["slots"]!.AsArray());

        f.Dispose();
        await nvr.StopAsync();
    }
}
