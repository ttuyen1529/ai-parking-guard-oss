using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>TUY-123: ảnh ngoại hình nhân viên và trạng thái trong ca.</summary>
public sealed class StaffAppearanceTests
{
    private static string Jpeg(int size = 300)
    {
        var b = new byte[size];
        b[0] = 0xFF;
        b[1] = 0xD8;
        b[^2] = 0xFF;
        b[^1] = 0xD9;
        return Convert.ToBase64String(b);
    }

    [Fact]
    public async Task Owner_adds_lists_limits_and_deletes_staff_photos_and_sets_shift()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var staff = await ReadJson(await owner.PostAsJsonAsync("/api/v1/staff", new { display_name = "Lan", role = "staff" }));
        var id = staff["id"]!.GetValue<string>();
        Assert.False(staff["on_shift"]!.GetValue<bool>());

        for (var i = 0; i < 5; i++)
        {
            var r = await owner.PostAsJsonAsync($"/api/v1/staff/{id}/appearance", new { image_base64 = Jpeg(300 + i) });
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync($"/api/v1/staff/{id}/appearance", new { image_base64 = Jpeg() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"/api/v1/staff/{id}/appearance", new { image_base64 = "không-phải-base64" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync($"/api/v1/staff/{id}/appearance", new { image_base64 = Convert.ToBase64String(new byte[300]) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsJsonAsync("/api/v1/staff/stf_x/appearance", new { image_base64 = Jpeg() })).StatusCode);

        var photos = await ReadJson<JsonArray>(await owner.GetAsync($"/api/v1/staff/{id}/appearance"));
        Assert.Equal(5, photos.Count);
        Assert.All(photos, p => Assert.Equal("ref_image", p!["kind"]!.GetValue<string>()));
        // Ảnh chỉ giữ trong ca: hết hạn sau tối đa 16 giờ.
        using (var c = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Apg.Edge.Db.Database>(f.Services).Open())
        {
            var exp = DateTimeOffset.Parse(Dapper.SqlMapper.ExecuteScalar<string>(c, "SELECT MAX(expires_at) FROM media WHERE owner_type = 'staff'")!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange((exp - DateTimeOffset.UtcNow).TotalHours, 15.9, 16.1);
        }

        var patched = await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/staff/{id}", new { on_shift = true }));
        Assert.True(patched["on_shift"]!.GetValue<bool>());
        Assert.Equal(5, patched["appearance_photos"]!.GetValue<int>());

        // Hết ca: ảnh bị xóa.
        var off = await ReadJson(await owner.PatchAsJsonAsync($"/api/v1/staff/{id}", new { on_shift = false }));
        Assert.Equal(0, off["appearance_photos"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.Created, (await owner.PostAsJsonAsync($"/api/v1/staff/{id}/appearance", new { image_base64 = Jpeg() })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/v1/staff/{id}/appearance")).StatusCode);
        Assert.Empty(await ReadJson<JsonArray>(await owner.GetAsync($"/api/v1/staff/{id}/appearance")));
    }
}
