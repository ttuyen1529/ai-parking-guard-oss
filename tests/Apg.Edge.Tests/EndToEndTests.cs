extern alias fakenvr;

using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>Đầu ghi giả (Kestrel thật) → apg-edge → R0 → cảnh báo qua WebSocket → ack/resolve qua REST.</summary>
public sealed class EndToEndTests
{
    [Fact]
    public async Task FakeHikvision_IntrusionAfterHours_RaisesAlertOnStream_ThenResolve()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var nvrUri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        await ReadJson(await owner.PatchAsJsonAsync("/api/v1/site", new { r0_mode = "live" })); // không lịch = ngoài giờ = armed

        var token = owner.DefaultRequestHeaders.Authorization!.Parameter!;
        var ws = await f.Server.CreateWebSocketClient().ConnectAsync(new Uri($"ws://localhost/api/v1/stream?token={token}"), CancellationToken.None);
        var hello = await Receive(ws);
        Assert.Equal("hello", hello["type"]!.GetValue<string>());

        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices",
            new { vendor = "hikvision", host = nvrUri.Host, http_port = nvrUri.Port, username = "apg", password = "x" }));
        Assert.Equal("FAKE-7604NI", dev["model"]!.GetValue<string>());
        Assert.Equal(4, dev["cameras"]!.AsArray().Count);

        // Fixture: fielddetection người ở kênh 2.
        var created = await ReceiveUntil(ws, "alert.created", TimeSpan.FromSeconds(20));
        var alert = created["data"]!;
        Assert.Equal("r0_intrusion", alert["code"]!.GetValue<string>());
        Assert.Equal("alert", alert["level"]!.GetValue<string>());
        Assert.False(alert["shadow"]!.GetValue<bool>());
        Assert.StartsWith("Có người vào khu để xe lúc", alert["title"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("Cổng", alert["camera"]!["name"]!.GetValue<string>()); // tên kênh FakeNvr (OB-9)

        var sound = await ReceiveUntil(ws, "sound.play", TimeSpan.FromSeconds(5));
        Assert.Equal("alert", sound["data"]!["sound"]!.GetValue<string>());

        var id = alert["id"]!.GetValue<string>();
        var snap = await ReadJson(await owner.GetAsync("/api/v1/counter/snapshot"));
        Assert.Contains(snap["alerts"]!.AsArray(), a => a!["id"]!.GetValue<string>() == id);

        // Ảnh chụp lúc nhận sự kiện được lưu mã hóa và lấy lại được qua URL ký.
        JsonNode? images = null;
        for (var i = 0; i < 20 && images is null; i++)
        {
            images = (await ReadJson(await owner.GetAsync($"/api/v1/alerts/{id}")))["images"]!["snapshot"];
            if (images is null)
            {
                await Task.Delay(200);
            }
        }

        Assert.NotNull(images);
        var bytes = await f.CreateClient().GetByteArrayAsync(images![0]!["url"]!.GetValue<string>());
        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);

        var acked = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/alerts/{id}/ack", new { }));
        Assert.Equal("acknowledged", acked["status"]!.GetValue<string>());
        Assert.NotNull(acked["acknowledged_by"]);

        var resolved = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/alerts/{id}/resolve", new { resolution = "false_detection", note = "mèo" }));
        Assert.Equal("resolved", resolved["status"]!.GetValue<string>());
        Assert.Equal("false_detection", resolved["resolution"]!.GetValue<string>());
        Assert.Equal("mèo", resolved["note"]!.GetValue<string>());

        var incidents = await ReadJson<JsonArray>(await owner.GetAsync("/api/v1/incidents"));
        Assert.Contains(incidents, i => i!["closed_at"] is not null);

        ws.Abort();
        f.Dispose(); // ngắt edge trước để luồng sự kiện đóng, đầu ghi giả dừng ngay
        await nvr.StopAsync();
    }

    [Fact]
    public async Task ShadowMode_RecordsAlertWithoutSound()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var nvrUri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync(); // r0_mode mặc định shadow
        var token = owner.DefaultRequestHeaders.Authorization!.Parameter!;
        var ws = await f.Server.CreateWebSocketClient().ConnectAsync(new Uri($"ws://localhost/api/v1/stream?token={token}"), CancellationToken.None);
        await Receive(ws);

        await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices", new { vendor = "dahua", host = nvrUri.Host, http_port = nvrUri.Port, username = "apg", password = "x" }));

        // Fixture Dahua: CrossLineDetection Start ở kênh 1.
        var created = await ReceiveUntil(ws, "alert.created", TimeSpan.FromSeconds(20), failOn: "sound.play");
        Assert.True(created["data"]!["shadow"]!.GetValue<bool>());
        f.Dispose(); // ngắt edge trước để luồng sự kiện đóng, đầu ghi giả dừng ngay
        await nvr.StopAsync();
    }

    private static async Task<JsonNode> ReceiveUntil(WebSocket ws, string type, TimeSpan timeout, string? failOn = null)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (true)
        {
            var m = await Receive(ws, cts.Token);
            var t = m["type"]!.GetValue<string>();
            Assert.False(failOn is not null && string.Equals(failOn, t, StringComparison.Ordinal), $"không được nhận {failOn}");
            if (t == type)
            {
                return m;
            }
        }
    }

    private static async Task<JsonNode> Receive(WebSocket ws, CancellationToken ct = default)
    {
        var buf = new byte[64 * 1024];
        var sb = new StringBuilder();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buf, ct);
            sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
        }
        while (!r.EndOfMessage);

        return JsonNode.Parse(sb.ToString())!;
    }
}
