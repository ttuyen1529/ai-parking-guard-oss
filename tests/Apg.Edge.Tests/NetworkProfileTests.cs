using System.Net;
using System.Net.Http.Json;
using Apg.Edge.Health;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>OB-5: phát hiện mạng Công cộng (tường lửa chặn điện thoại) và đổi sang Riêng tư khi chủ quán đồng ý.</summary>
public sealed class NetworkProfileTests
{
    private sealed class FakeProfiles : INetworkProfiles
    {
        public string Category { get; private set; } = "Public";

        public Task<IReadOnlyList<NetProfile>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<NetProfile>>([new NetProfile("Wi-Fi", Category, "Internet"), new NetProfile("Ethernet 2", "Public", "Disconnected")]);

        public Task<IReadOnlyList<string>> MakePrivateAsync(CancellationToken ct)
        {
            Category = "Private";
            return Task.FromResult<IReadOnlyList<string>>(["Wi-Fi"]);
        }
    }

    [Fact]
    public void Parse_handles_single_object_array_and_domain()
    {
        var one = WindowsNetworkProfiles.Parse("""{"alias":"Wi-Fi","category":"Public","connectivity":"Internet"}""");
        Assert.True(Assert.Single(one).BlocksPhones);

        var many = WindowsNetworkProfiles.Parse("""[{"alias":"Wi-Fi","category":"DomainAuthenticated","connectivity":"Internet"},{"alias":"vEthernet","category":"Public","connectivity":"NoTraffic"}]""");
        Assert.Equal("Domain", many[0].Category);
        Assert.All(many, p => Assert.False(p.BlocksPhones)); // card không có mạng thì không tính
        Assert.Empty(WindowsNetworkProfiles.Parse(""));
    }

    [Fact]
    public async Task Status_reports_public_network_and_owner_can_make_it_private()
    {
        var fake = new FakeProfiles();
        using var f = new EdgeFactory();
        using var app = f.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<INetworkProfiles>(fake)));
        var anon = app.CreateClient();
        var st = await ReadJson(await anon.GetAsync("/api/v1/setup/status"));
        Assert.True(st["phones_blocked"]!.GetValue<bool>());
        Assert.Equal("Wi-Fi", st["network"]![0]!["interface_alias"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/setup/network/private", new { })).StatusCode);

        var boot = await ReadJson(await anon.PostAsJsonAsync("/api/v1/auth/bootstrap", new { }));
        anon.DefaultRequestHeaders.Authorization = new("Bearer", boot["token"]!.GetValue<string>());
        var after = await ReadJson(await anon.PostAsJsonAsync("/api/v1/setup/network/private", new { }));
        Assert.False(after["phones_blocked"]!.GetValue<bool>());
        Assert.Equal("Private", fake.Category);
    }
}
