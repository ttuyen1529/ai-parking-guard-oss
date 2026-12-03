extern alias fakenvr;

using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>OB-9: thêm đầu ghi thì lấy tên kênh và đoán vai trò; người cài bấm "Đúng" hoặc đổi thì thành đã xác nhận.</summary>
public sealed class CameraRoleGuessEdgeTests
{
    [Theory]
    [InlineData("hikvision")]
    [InlineData("dahua")]
    public async Task Adding_device_reads_channel_names_and_guesses_roles(string vendor)
    {
        await using var nvr = fakenvr::FakeNvr.FakeNvrApp.Build(["--urls", "http://127.0.0.1:0", "--names", "Bãi xe,Cổng,Quầy thu ngân"], Path.Combine(AppContext.BaseDirectory, "fixtures"));
        await nvr.StartAsync();
        var nvrUri = new Uri(nvr.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var dev = await ReadJson(await owner.PostAsJsonAsync("/api/v1/devices",
            new { vendor, host = nvrUri.Host, http_port = nvrUri.Port, username = "apg", password = "x" }));
        var cams = dev["cameras"]!.AsArray();
        Assert.Equal(["Bãi xe", "Cổng", "Quầy thu ngân", "Camera 04"], cams.Select(c => c!["name"]!.GetValue<string>()));
        Assert.Equal(["parking", "entrance", "indoor", "parking"], cams.Select(c => c!["role"]!.GetValue<string>()));
        Assert.Equal(["guess", "guess", "guess", "default"], cams.Select(c => c!["role_source"]!.GetValue<string>()));

        // "Đúng" = gửi lại đúng vai trò đã đoán; đổi tên không làm mất trạng thái đoán.
        var id = cams[3]!["id"]!.GetValue<string>();
        Assert.Equal("default", (await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/cameras/{id}", new { name = "Sau nhà" })))["role_source"]!.GetValue<string>());
        var ok = await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/cameras/{id}", new { role = "parking" }));
        Assert.Equal("owner", ok["role_source"]!.GetValue<string>());
        (await owner.PatchAsJsonAsync($"/api/v1/cameras/{cams[2]!["id"]!.GetValue<string>()}", new { role = "other" })).EnsureSuccessStatusCode();
        var report = await ReadJson(await owner.GetAsync("/api/v1/setup/report")); // OB-11
        Assert.Equal(1, report["suggestions_confirmed"]!.GetValue<int>());
        Assert.Equal(1, report["suggestions_changed"]!.GetValue<int>());
        await nvr.StopAsync();
    }
}
