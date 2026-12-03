extern alias fakenvr;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

public sealed class ZonesAndDiscoveryTests
{
    [Fact]
    public async Task Zones_PutValidatesAndReplaces_DiscoveryFindsFakeNvr()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var nvrUri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices",
            new { vendor = "hikvision", host = nvrUri.Host, http_port = nvrUri.Port, username = "apg", password = "x" }));
        var cam = dev["cameras"]![0]!["id"]!.GetValue<string>();

        var zones = new
        {
            zones = new object[]
            {
                new { kind = "parking_area", label = "Bãi trước", points_img = new[] { new[] { 0.05, 0.4 }, new[] { 0.95, 0.4 }, new[] { 0.95, 0.95 }, new[] { 0.05, 0.95 } }, nvr_rule_id = "1" },
                new { kind = "exit_line", label = "Lối ra", points_img = new[] { new[] { 0.1, 0.97 }, new[] { 0.9, 0.97 } }, out_direction = "right" },
            },
        };
        var saved = await ReadJson<JsonArray>(await owner.PutAsJsonAsync($"/api/v1/cameras/{cam}/zones", zones));
        Assert.Equal(2, saved.Count);
        Assert.StartsWith("zone_", saved[0]!["id"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("1", saved[0]!["nvr_rule_id"]!.GetValue<string>());
        Assert.Equal(2, (await ReadJson<JsonArray>(await owner.GetAsync($"/api/v1/cameras/{cam}/zones"))).Count);

        var bad = await owner.PutAsJsonAsync($"/api/v1/cameras/{cam}/zones",
            new { zones = new[] { new { kind = "exit_line", points_img = new[] { new[] { 0.1, 0.5 }, new[] { 0.9, 0.5 } } } } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var err = (await bad.Content.ReadFromJsonAsync<JsonObject>())!["error"]!;
        Assert.Equal("zones_invalid", err["code"]!.GetValue<string>());
        Assert.Equal("line_needs_direction", err["details"]!["problems"]![0]!["code"]!.GetValue<string>());
        Assert.Equal(2, (await ReadJson<JsonArray>(await owner.GetAsync($"/api/v1/cameras/{cam}/zones"))).Count); // không bị ghi đè

        var job = await ReadJson(await owner.PostAsJsonAsync("/api/v1/discovery/scans",
            new { subnets = new[] { "127.0.0.1/32" }, ports = new[] { nvrUri.Port, 1 } }));
        var id = job["job_id"]!.GetValue<string>();
        JsonObject result;
        var tries = 0;
        do
        {
            await Task.Delay(100);
            result = await ReadJson(await owner.GetAsync($"/api/v1/discovery/scans/{id}"));
        }
        while (result["status"]!.GetValue<string>() == "running" && ++tries < 50);

        var found = Assert.Single(result["found"]!.AsArray());
        Assert.Equal("127.0.0.1", found!["host"]!.GetValue<string>());
        Assert.Equal(nvrUri.Port, Assert.Single(found["open_ports"]!.AsArray())!.GetValue<int>());

        // Hiệu chỉnh 4 điểm → vùng có toạ độ mét, camera "đã hiệu chỉnh".
        var calib = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/cameras/{cam}/calibration", new
        {
            points_img = new[] { new[] { 0.2, 0.9 }, new[] { 0.8, 0.9 }, new[] { 0.65, 0.45 }, new[] { 0.35, 0.45 } },
            distances_m = new[] { new { from = 1, to = 2, meters = 2.4 }, new { from = 2, to = 3, meters = 4.0 } },
        }));
        Assert.Equal("good", calib["quality"]!.GetValue<string>());
        Assert.True(calib["grid_img"]!.AsArray().Count >= 8);
        var zonesAfter = await ReadJson<JsonArray>(await owner.GetAsync($"/api/v1/cameras/{cam}/zones"));
        Assert.NotNull(zonesAfter[0]!["points_ground"]);
        Assert.Contains(await ReadJson<JsonArray>(await owner.GetAsync("/api/v1/cameras")), c => c!["id"]!.GetValue<string>() == cam && c["calibrated"]!.GetValue<bool>());
        var badCal = await owner.PostAsJsonAsync($"/api/v1/cameras/{cam}/calibration", new { points_img = new[] { new[] { 0.1, 0.1 } }, distances_m = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, badCal.StatusCode);

        var synced = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/cameras/{cam}/zones/sync-nvr", new { }));
        Assert.Equal(2, synced["zones"]!.AsArray().Count);
        Assert.Equal("1", synced["zones"]![0]!["nvr_rule_id"]!.GetValue<string>());
        Assert.Equal("exit_line", synced["zones"]![1]!["kind"]!.GetValue<string>());

        // Nghe thử 10 s (một vòng fixture là 8 s): fixture Hikvision có fielddetection người → "smart".
        var test = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/devices/{dev["id"]!.GetValue<string>()}/event-test", new { seconds = 10 }));
        Assert.Equal("smart", test["verdict"]!.GetValue<string>());
        Assert.Contains(test["events"]!.AsArray(), e => e!["kind"]!.GetValue<string>() == "intrusion" && e["camera_name"]!.GetValue<string>() == "Cổng");

        f.Dispose();
        await nvr.StopAsync();
    }
}
