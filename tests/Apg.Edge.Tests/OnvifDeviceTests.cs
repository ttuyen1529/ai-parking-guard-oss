extern alias fakenvr;

using System.Net.Http.Json;
using Apg.Edge.Db;
using Dapper;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>TUY-109: thêm camera hãng khác qua ONVIF, nhận motion qua PullPoint, lấy ảnh chụp qua GetSnapshotUri.</summary>
public sealed class OnvifDeviceTests
{
    [Fact]
    public async Task OnvifCamera_ProbePullPointEventsAndSnapshot()
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0", "--channels", "2"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var uri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices",
            new { vendor = "onvif", host = uri.Host, http_port = uri.Port, username = "apg", password = "x" }));
        Assert.Equal("onvif", dev["vendor"]!.GetValue<string>());
        Assert.Equal("FakeVendor FAKE-IPC-ONVIF", dev["model"]!.GetValue<string>());
        Assert.Equal(2, dev["cameras"]!.AsArray().Count);
        var devId = dev["id"]!.GetValue<string>();
        var cam = dev["cameras"]![0]!["id"]!.GetValue<string>();

        // Ảnh chụp: GetProfiles → GetSnapshotUri → GET.
        var snap = await ReadJson(await owner.PostAsJsonAsync($"/api/v1/cameras/{cam}/snapshot", new { }));
        Assert.Equal("image/jpeg", snap["mime"]!.GetValue<string>());

        // Sự kiện: FakeNvr trả motion bật/tắt mỗi giây trên kênh 1.
        var db = f.Services.GetRequiredService<Database>();
        long n = 0;
        for (var i = 0; i < 40 && n < 2; i++)
        {
            await Task.Delay(250);
            using var c = db.Open();
            n = c.ExecuteScalar<long>("SELECT COUNT(*) FROM nvr_event WHERE device_id = @devId AND kind = 'motion' AND channel = 1", new { devId });
        }

        Assert.True(n >= 2, $"chỉ nhận {n} sự kiện motion");
        var online = await ReadJson(await owner.GetAsync($"/api/v1/devices/{devId}"));
        Assert.Equal("online", online["status"]!.GetValue<string>());
    }
}
