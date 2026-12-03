using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Apg.Edge.Tests;

public sealed class ApiTests : IClassFixture<EdgeFactory>
{
    private readonly EdgeFactory _f;

    public ApiTests(EdgeFactory f) => _f = f;

    [Fact]
    public async Task Auth_BootstrapPairMeRevoke()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();

        // Chỉ khởi tạo được một lần.
        var again = await f.CreateClient().PostAsJsonAsync("/api/v1/auth/bootstrap", new { });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var anon = await f.CreateClient().GetAsync("/api/v1/site");
        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);
        Assert.Equal("unauthorized", (await anon.Content.ReadFromJsonAsync<JsonObject>())!["error"]!["code"]!.GetValue<string>());

        var code = await ReadJson(await owner.PostAsJsonAsync("/api/v1/auth/pairing-codes", new { role = "staff", kind = "counter" }));
        Assert.Equal(6, code["code"]!.GetValue<string>().Length);

        var pair = await ReadJson(await f.CreateClient().PostAsJsonAsync("/api/v1/auth/pair",
            new { code = code["code"]!.GetValue<string>(), device_name = "Máy quầy", kind = "counter" }));
        var staff = f.CreateClient();
        staff.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pair["token"]!.GetValue<string>());

        var me = await ReadJson(await staff.GetAsync("/api/v1/auth/me"));
        Assert.Equal("staff", me["role"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/schedule")).StatusCode);

        // Mã ghép dùng một lần.
        var reuse = await f.CreateClient().PostAsJsonAsync("/api/v1/auth/pair", new { code = code["code"]!.GetValue<string>(), device_name = "x", kind = "phone" });
        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);

        // Khay trên chính máy: token vai trò tray, chỉ nghe stream và ack.
        var trayPair = await ReadJson(await f.CreateClient().PostAsync("/api/v1/auth/local-tray", null));
        var tray = f.CreateClient();
        tray.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", trayPair["token"]!.GetValue<string>());
        Assert.Equal("tray", (await ReadJson(await tray.GetAsync("/api/v1/auth/me")))["role"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await tray.GetAsync("/api/v1/site")).StatusCode);

        var clientId = pair["client"]!["id"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/v1/clients/{clientId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Site_ScheduleAndArmed()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();

        var site = await ReadJson(await owner.GetAsync("/api/v1/site"));
        Assert.Equal("Quán thử", site["name"]!.GetValue<string>());
        Assert.Equal("shadow", site["r0_mode"]!.GetValue<string>());
        Assert.Equal("after_hours_only", site["mode"]!.GetValue<string>());
        Assert.True(site["now_armed"]!.GetValue<bool>()); // chưa có lịch = luôn ngoài giờ

        // Mở cửa cả tuần 00:00–23:59 → gần như luôn trong giờ.
        var weekly = Enumerable.Range(0, 7).Select(d => new { weekday = d, open_time = "00:00", close_time = "23:59" }).ToArray();
        var put = await owner.PutAsJsonAsync("/api/v1/schedule", new { weekly, exceptions = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(7, (await ReadJson(await owner.GetAsync("/api/v1/schedule")))["weekly"]!.AsArray().Count);

        var bad = await owner.PutAsJsonAsync("/api/v1/schedule", new { weekly = new[] { new { weekday = 0, open_time = "7h", close_time = "22:00" } }, exceptions = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var unattended = await ReadJson(await owner.PostAsJsonAsync("/api/v1/site/unattended", new { minutes = 30 }));
        Assert.NotNull(unattended["unattended_until"]);

        var patched = await ReadJson(await owner.PatchAsJsonAsync("/api/v1/site", new { r0_mode = "live", retention_hours = 500 }));
        Assert.Equal("live", patched["r0_mode"]!.GetValue<string>());
        Assert.Equal(72, patched["retention_hours"]!.GetValue<int>()); // kẹp trong 24..72
    }

    [Fact]
    public async Task IdempotencyKey_ReplaysFirstResult()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var key = Guid.NewGuid().ToString();

        async Task<JsonObject> AddStaff(string name)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/staff") { Content = JsonContent.Create(new { display_name = name, role = "staff" }) };
            req.Headers.Add("Idempotency-Key", key);
            return await ReadJson(await owner.SendAsync(req));
        }

        var a = await AddStaff("Lan");
        var b = await AddStaff("Lan (bấm lại)");
        Assert.Equal(a["id"]!.GetValue<string>(), b["id"]!.GetValue<string>());
        Assert.Equal(2, (await ReadJson<JsonArray>(await owner.GetAsync("/api/v1/staff"))).Count); // chủ quán + Lan
    }

    [Fact]
    public async Task UnknownApiPath_Returns404Json()
    {
        var r = await _f.CreateClient().GetAsync("/api/v1/khong-co");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    internal static Task<JsonObject> ReadJson(HttpResponseMessage r) => ReadJson<JsonObject>(r);

    internal static async Task<T> ReadJson<T>(HttpResponseMessage r)
        where T : JsonNode
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {text}");
        return (T)JsonNode.Parse(text)!;
    }
}
