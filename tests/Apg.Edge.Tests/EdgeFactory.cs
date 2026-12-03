using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Apg.Edge.Tests;

/// <summary>apg-edge trong tiến trình test, dữ liệu ở thư mục tạm riêng.</summary>
public sealed class EdgeFactory : WebApplicationFactory<Program>
{

    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "apg-test-" + Guid.NewGuid().ToString("n"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("Apg:DataDir", DataDir);
        builder.UseEnvironment("Testing");
    }

    /// <summary>Khởi tạo chủ quán và trả client đã gắn token owner.</summary>
    public async Task<HttpClient> OwnerAsync()
    {
        var c = CreateClient();
        var r = await c.PostAsJsonAsync("/api/v1/auth/bootstrap", new { owner_name = "Tuyển", site_name = "Quán thử" });
        r.EnsureSuccessStatusCode();
        var body = await r.Content.ReadFromJsonAsync<JsonObject>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!["token"]!.GetValue<string>());
        return c;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            Directory.Delete(DataDir, recursive: true);
        }
        catch (IOException)
        {
            // SQLite có thể còn giữ file một lúc
        }
    }
}
