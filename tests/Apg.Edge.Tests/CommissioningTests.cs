extern alias fakenvr;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

public sealed class CommissioningTests
{
    [Fact]
    public async Task ExitWalk_WithSmartEvent_SuggestsAfterHours_FinishStartsShadow_AuditAndErase()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var nvrUri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        await ReadJson(await owner.PatchAsJsonAsync("/api/v1/site", new { r0_mode = "live" }));
        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices",
            new { vendor = "hikvision", host = nvrUri.Host, http_port = nvrUri.Port, username = "apg", password = "x" }));
        var cam2 = dev["cameras"]![1]!["id"]!.GetValue<string>();
        var cam3 = dev["cameras"]![2]!["id"]!.GetValue<string>();

        var run = await ReadJson(await owner.PostAsJsonAsync("/api/v1/commissioning/runs", new { }));
        var runId = run["id"]!.GetValue<string>();
        Assert.Equal("unsupported", run["suggested_mode"]!.GetValue<string>());

        // Kênh 2: fixture có fielddetection người → đạt. Kênh 3: chỉ VMD (motion thô) → trượt.
        var w2 = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{runId}/walks", new { action = "start", kind = "exit", camera_id = cam2, lighting = "day" }));
        var w3 = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{runId}/walks", new { action = "start", kind = "exit", camera_id = cam3, lighting = "ir" }));
        await Task.Delay(TimeSpan.FromSeconds(9)); // fixture 8 phần, mỗi phần 1 s

        var s2 = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{runId}/walks", new { action = "stop", walk_id = w2["id"]!.GetValue<string>() }));
        Assert.True(s2["passed"]!.GetValue<bool>());
        Assert.True(s2["smart_event"]!.GetValue<bool>());
        Assert.NotNull(s2["latency_ms"]);

        var s3 = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{runId}/walks", new { action = "stop", walk_id = w3["id"]!.GetValue<string>() }));
        Assert.True(s3["nvr_event_seen"]!.GetValue<bool>());
        Assert.False(s3["passed"]!.GetValue<bool>()); // chỉ motion thô

        var latest = await ReadJson(await owner.GetAsync("/api/v1/commissioning/runs/latest"));
        Assert.Equal("unsupported", latest["suggested_mode"]!.GetValue<string>());

        // Thử lại kênh 3 bằng kênh 2 coi như đã đổi góc: chỉ giữ lượt đạt bằng phiên mới.
        var run2 = await ReadJson(await owner.PostAsJsonAsync("/api/v1/commissioning/runs", new { }));
        var run2Id = run2["id"]!.GetValue<string>();
        var w = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{run2Id}/walks", new { action = "start", kind = "exit", camera_id = cam2 }));
        await Task.Delay(TimeSpan.FromSeconds(9));
        await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{run2Id}/walks", new { action = "stop", walk_id = w["id"]!.GetValue<string>() }));
        Assert.Equal("after_hours_only", (await ReadJson(await owner.GetAsync($"/api/v1/commissioning/runs/{run2Id}")))["suggested_mode"]!.GetValue<string>());

        var tooHigh = await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{run2Id}/finish", new { mode = "full" });
        Assert.Equal(HttpStatusCode.Conflict, tooHigh.StatusCode);
        await ReadJson(await owner.PostAsJsonAsync($"/api/v1/commissioning/runs/{run2Id}/finish", new { mode = "after_hours_only", notes = "thử" }));

        var site = await ReadJson(await owner.GetAsync("/api/v1/site"));
        Assert.Equal("after_hours_only", site["mode"]!.GetValue<string>());
        Assert.Equal("shadow", site["r0_mode"]!.GetValue<string>());
        Assert.NotNull(site["shadow_started_at"]);

        var audit = await ReadJson<JsonArray>(await owner.GetAsync("/api/v1/audit-log"));
        var actions = audit.Select(a => a!["action"]!.GetValue<string>()).ToList();
        Assert.Contains("add_device", actions);
        Assert.Contains("commissioning_finish", actions);
        Assert.Contains("change_setting", actions);
        Assert.Contains("Máy quầy", audit.First(a => a!["action"]!.GetValue<string>() == "add_device")!["actor"]!.GetValue<string>(), StringComparison.Ordinal);

        // Ảnh chụp của các cảnh báo R0 trước đó bị xóa theo yêu cầu.
        var erase = await ReadJson(await owner.PostAsJsonAsync("/api/v1/data/erase",
            new { from = DateTimeOffset.UtcNow.AddHours(-1), to = DateTimeOffset.UtcNow.AddMinutes(1), camera_id = cam2 }));
        Assert.True(erase["deleted_media"]!.GetValue<int>() > 0);
        Assert.Contains("erase_data", (await ReadJson<JsonArray>(await owner.GetAsync("/api/v1/audit-log"))).Select(a => a!["action"]!.GetValue<string>()));

        f.Dispose();
        await nvr.StopAsync();
    }
}
