// apg-edge: dịch vụ Windows chính (docs/tech/01 mục 1.2).
// Dev: `dotnet run --project src/Apg.Edge -- --dev` chạy như ứng dụng console, dữ liệu ở ./.apg-data.
using System.Threading.RateLimiting;
using Apg.Edge;
using Apg.Edge.Api;
using Apg.Edge.Auth;
using Apg.Edge.Db;
using Apg.Edge.Devices;
using Apg.Edge.Engine;
using Apg.Edge.Json;
using Apg.Edge.Media;
using Apg.Edge.Realtime;
using Apg.Platform;

// OB-5: bộ gỡ cài đặt gọi `apg-edge revert-network` để trả mạng về Công cộng nếu lúc cài đã đổi sang Riêng tư.
if (args.Length > 0 && string.Equals(args[0], "revert-network", StringComparison.Ordinal))
{
    Console.WriteLine($"Trả {Apg.Edge.Health.WindowsNetworkProfiles.Revert(new EdgeOptions().ConfigDir)} kết nối về Công cộng.");
    return;
}

// "--dev" là cờ không có giá trị; bỏ đi trước khi đưa cho bộ đọc cấu hình dòng lệnh,
// nếu không nó nuốt tham số kế tiếp (ví dụ --Apg:DataDir=...) làm giá trị của chính nó.
var exportOpenApi = args.Length > 0 && string.Equals(args[0], "export-openapi", StringComparison.Ordinal);
var hostArgs = args.Where(a => !string.Equals(a, "--dev", StringComparison.Ordinal) && !string.Equals(a, "export-openapi", StringComparison.Ordinal)).ToArray();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = hostArgs,
    ContentRootPath = AppContext.BaseDirectory,
});

var options = builder.Configuration.GetSection("Apg").Get<EdgeOptions>() ?? new EdgeOptions();
if (exportOpenApi)
{
    // Chỉ dựng tài liệu API: dữ liệu ở thư mục tạm, không kết nối đầu ghi, cổng ngẫu nhiên trên loopback.
    options.DataDir = Path.Combine(Path.GetTempPath(), "apg-openapi-" + Guid.NewGuid().ToString("n"));
    options.DisableDeviceConnections = true;
    options.Urls = "http://127.0.0.1:0";
}

builder.Host.UseWindowsService(o => o.ServiceName = "apg-edge");
builder.WebHost.UseUrls(options.Urls);
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "AI Parking Guard edge API";
    doc.Info.Description = "Hợp đồng giữa apg-edge và giao diện (docs/tech/06). Sinh bằng `dotnet run --project src/Apg.Edge -- export-openapi`.";
    doc.Info.Version = "v1";
    // Bỏ địa chỉ máy đang chạy (cổng ngẫu nhiên) để file sinh ra ổn định; client gọi cùng gốc với trang web.
    doc.Servers?.Clear();
    return Task.CompletedTask;
}));

builder.Services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("pair", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => new Database(options.DbPath));
builder.Services.AddSingleton(_ => new PortablePlatform(options.ConfigDir));
builder.Services.AddSingleton<IPlatform>(sp => sp.GetRequiredService<PortablePlatform>());
builder.Services.AddSingleton<SiteStore>();
builder.Services.AddSingleton<AuthStore>();
builder.Services.AddSingleton<DeviceStore>();
builder.Services.AddSingleton<OnboardingStore>();
builder.Services.AddSingleton<EventStore>();
builder.Services.AddSingleton<ZoneStore>();
builder.Services.AddSingleton<TicketStore>();
builder.Services.AddSingleton<ReviewStore>();
builder.Services.AddSingleton<CalibrationStore>();
builder.Services.AddSingleton<AuditStore>();
builder.Services.AddSingleton<Commissioning>();
builder.Services.AddSingleton<Apg.Edge.Health.SystemMetrics>();
builder.Services.AddSingleton<Apg.Edge.Health.INetworkProfiles, Apg.Edge.Health.WindowsNetworkProfiles>();
builder.Services.AddHostedService<Apg.Edge.Health.NetworkWatch>();
builder.Services.AddSingleton<DiscoveryService>();
builder.Services.AddSingleton<MediaService>();
builder.Services.AddSingleton<StreamHub>();
builder.Services.AddSingleton<SnapshotFetcher>();
builder.Services.AddSingleton<AlertMapper>();
builder.Services.AddSingleton<GuardEngine>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<GuardEngine>());
builder.Services.AddSingleton<DeviceSupervisor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DeviceSupervisor>());
builder.Services.AddSingleton<Apg.Edge.Engine.VisionSupervisor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Apg.Edge.Engine.VisionSupervisor>());

var app = builder.Build();

var db = app.Services.GetRequiredService<Database>();
db.Migrate();
app.Services.GetRequiredService<SiteStore>().EnsureSite();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
app.UseRateLimiter();
app.Use(ApiAuth.Middleware);

// web/dist được chép vào wwwroot lúc build bộ cài; có thì phục vụ luôn giao diện.
var webRoot = Path.GetFullPath(options.WebRoot ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"));
if (Directory.Exists(webRoot))
{
    var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(webRoot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
}

Endpoints.Map(app);
app.MapOpenApi("/api/openapi/{documentName}.json");
app.MapFallback(ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
    {
        return ApiAuth.Error(404, "not_found", "Không có endpoint này.").ExecuteAsync(ctx);
    }

    // SPA: mọi đường dẫn không phải /api trả index.html (web/README).
    var index = Path.Combine(webRoot, "index.html");
    return File.Exists(index) ? ctx.Response.SendFileAsync(index) : ApiAuth.Error(404, "web_not_built", "Chưa có giao diện (web/dist).").ExecuteAsync(ctx);
});

if (exportOpenApi)
{
    await app.StartAsync().ConfigureAwait(false);
    var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
        .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
    using var http = new HttpClient();
    var json = await http.GetStringAsync(new Uri(address + "/api/openapi/v1.json")).ConfigureAwait(false);
    var outPath = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : Path.Combine(FindRepoRoot(), "contracts", "openapi.json");
    var pretty = System.Text.Json.Nodes.JsonNode.Parse(json)!.ToJsonString(new System.Text.Json.JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    });
    await File.WriteAllTextAsync(outPath, pretty.ReplaceLineEndings("\n") + "\n").ConfigureAwait(false);
    Console.WriteLine($"Đã ghi {outPath}");
    await app.StopAsync().ConfigureAwait(false);
    return;
}

await app.RunAsync().ConfigureAwait(false);

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ApgGuard.slnx")))
    {
        dir = dir.Parent;
    }

    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

/// <summary>Cho WebApplicationFactory trong test.</summary>
public partial class Program;
