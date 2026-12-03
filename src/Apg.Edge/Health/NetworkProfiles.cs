using System.Diagnostics;
using System.Text.Json;

namespace Apg.Edge.Health;

/// <summary>Một kết nối mạng đang dùng: tên card, loại mạng Windows (public / private / domain), có ra được mạng không.</summary>
public sealed record NetProfile(string InterfaceAlias, string Category, string Connectivity)
{
    /// <summary>Card đang thật sự kết nối (có mạng nội bộ hoặc Internet).</summary>
    public bool Active => Connectivity is "Internet" or "LocalNetwork";

    /// <summary>Tường lửa chỉ mở cổng 8640 cho mạng Riêng tư (Product.wxs): ở Công cộng thì điện thoại trong quán không vào được.</summary>
    public bool BlocksPhones => Active && Category is "Public";
}

/// <summary>
/// OB-5 (docs/tech/10 mục 10.3, màn 0): đọc và đổi loại mạng Windows. Đọc không cần quyền admin; đổi cần, nên chỉ chạy được trong
/// dịch vụ apg-edge (LocalSystem). Gọi PowerShell <c>Get/Set-NetConnectionProfile</c> để không phải thêm thư viện WMI.
/// Trước khi đổi lần đầu, ghi loại mạng cũ vào <c>config/network-before.json</c> để bộ gỡ cài đặt trả lại như cũ.
/// </summary>
public interface INetworkProfiles
{
    Task<IReadOnlyList<NetProfile>> ListAsync(CancellationToken ct);

    /// <summary>Đặt mọi card đang kết nối ở Công cộng sang Riêng tư. Trả danh sách card đã đổi.</summary>
    Task<IReadOnlyList<string>> MakePrivateAsync(CancellationToken ct);
}

public sealed class WindowsNetworkProfiles(EdgeOptions options, ILogger<WindowsNetworkProfiles> log) : INetworkProfiles
{
    private string BeforePath => Path.Combine(options.ConfigDir, "network-before.json");

    public async Task<IReadOnlyList<NetProfile>> ListAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var json = await PowerShellAsync(
            "Get-NetConnectionProfile | ForEach-Object { [pscustomobject]@{ alias = $_.InterfaceAlias; category = [string]$_.NetworkCategory; connectivity = [string]$_.IPv4Connectivity } } | ConvertTo-Json -Compress",
            ct).ConfigureAwait(false);
        return Parse(json);
    }

    public async Task<IReadOnlyList<string>> MakePrivateAsync(CancellationToken ct)
    {
        var targets = (await ListAsync(ct).ConfigureAwait(false)).Where(p => p.BlocksPhones).Select(p => p.InterfaceAlias).ToList();
        if (targets.Count == 0)
        {
            return [];
        }

        // Ghi lại trước khi đổi (chỉ lần đầu), để gỡ cài đặt trả về Công cộng.
        if (!File.Exists(BeforePath))
        {
            Directory.CreateDirectory(options.ConfigDir);
            await File.WriteAllTextAsync(BeforePath, JsonSerializer.Serialize(targets.Select(a => new { alias = a, category = "Public" })), ct).ConfigureAwait(false);
        }

        foreach (var alias in targets)
        {
            await PowerShellAsync($"Set-NetConnectionProfile -InterfaceAlias '{alias.Replace("'", "''", StringComparison.Ordinal)}' -NetworkCategory Private -ErrorAction Stop", ct).ConfigureAwait(false);
            log.LogInformation("Đổi mạng {Alias} từ Công cộng sang Riêng tư (chủ quán đồng ý)", alias);
        }

        return targets;
    }

    /// <summary>Gỡ cài đặt (<c>apg-edge revert-network</c>, custom action của MSI): trả các card đã đổi về Công cộng.</summary>
    public static int Revert(string configDir)
    {
        var path = Path.Combine(configDir, "network-before.json");
        if (!File.Exists(path) || !OperatingSystem.IsWindows())
        {
            return 0;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var n = 0;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var alias = e.GetProperty("alias").GetString()!.Replace("'", "''", StringComparison.Ordinal);
            try
            {
                PowerShellAsync($"Set-NetConnectionProfile -InterfaceAlias '{alias}' -NetworkCategory Public -ErrorAction Stop", CancellationToken.None).GetAwaiter().GetResult();
                n++;
            }
            catch (InvalidOperationException)
            {
                // card không còn: bỏ qua
            }
        }

        File.Delete(path);
        return n;
    }

    /// <summary>JSON của Get-NetConnectionProfile: một object khi chỉ có một card, mảng khi nhiều card.</summary>
    public static IReadOnlyList<NetProfile> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        return [.. items.Select(e => new NetProfile(
            e.GetProperty("alias").GetString() ?? "",
            e.GetProperty("category").GetString() switch { "DomainAuthenticated" => "Domain", { } c => c, null => "Unknown" },
            e.GetProperty("connectivity").GetString() ?? "Unknown"))];
    }

    private static async Task<string> PowerShellAsync(string command, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được PowerShell");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = await p.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await p.WaitForExitAsync(ct).ConfigureAwait(false);
        if (p.ExitCode != 0)
        {
            throw new InvalidOperationException(stderr.Trim().Split('\n')[0]);
        }

        return await stdout.ConfigureAwait(false);
    }
}
