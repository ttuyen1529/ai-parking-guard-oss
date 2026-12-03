using System.Net;
using System.Net.Http.Json;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>OB-4: trang /setup hỏi trạng thái máy không cần token, rồi tự tạo chủ quán từ máy quầy.</summary>
public sealed class SetupTests
{
    [Fact]
    public async Task SetupStatus_IsAnonymous_AndFlipsAfterBootstrap()
    {
        using var f = new EdgeFactory();
        var anon = f.CreateClient();
        var before = await ReadJson(await anon.GetAsync("/api/v1/setup/status"));
        Assert.False(before["has_owner"]!.GetValue<bool>());
        Assert.True(before["local"]!.GetValue<bool>()); // TestServer coi như gọi từ chính máy

        var boot = await anon.PostAsJsonAsync("/api/v1/auth/bootstrap", new { });
        Assert.Equal(HttpStatusCode.OK, boot.StatusCode);
        Assert.True((await ReadJson(await anon.GetAsync("/api/v1/setup/status")))["has_owner"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, (await anon.PostAsJsonAsync("/api/v1/auth/bootstrap", new { })).StatusCode);
    }
}
