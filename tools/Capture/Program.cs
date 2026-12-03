// apg-capture: dò và ghi thiết bị ở pha khảo sát (TUY-100), chạy được trên Linux/Windows/macOS.
//   apg-capture discover
//   apg-capture probe   --host 192.168.1.64 [--user admin]
//   apg-capture watch   --host 192.168.1.64 --vendor hikvision|dahua [--user admin]
//   apg-capture record  --host 192.168.1.64 --vendor hikvision|dahua --minutes 10 [--out file.txt]
// Mật khẩu lấy từ biến môi trường APG_PASS (Ezviz: "verification code" in trên tem camera), không nhận qua tham số.
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using Apg.Connectors.Discovery;
using Apg.Connectors.Onvif;
using Apg.Connectors.Streaming;

var cmd = args.Length > 0 ? args[0] : "help";
var opt = ParseArgs(args.Skip(1).ToArray());
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    return cmd switch
    {
        "discover" => await Discover(cts.Token),
        "probe" => await Probe(opt, cts.Token),
        "watch" => await Watch(opt, cts.Token),
        "record" => await Record(opt, cts.Token),
        _ => Help(),
    };
}
catch (OperationCanceledException)
{
    return 130;
}

static int Help()
{
    Console.WriteLine("""
        apg-capture discover
        apg-capture probe  --host IP [--user admin]
        apg-capture watch  --host IP --vendor hikvision|dahua [--user admin]
        apg-capture record --host IP --vendor hikvision|dahua [--minutes 10] [--out file.txt]
        Mật khẩu: export APG_PASS=...   (Ezviz: mã xác minh 6 chữ in hoa trên tem)
        """);
    return 1;
}

static async Task<int> Discover(CancellationToken ct)
{
    Console.WriteLine("Gửi WS-Discovery Probe, nghe 4 s...");
    var found = await WsDiscovery.ProbeAsync(TimeSpan.FromSeconds(4), ct);
    if (found.Count == 0)
    {
        Console.WriteLine("Không thấy thiết bị ONVIF nào. Camera có thể tắt ONVIF/multicast; thử 'probe --host IP'.");
    }

    foreach (var d in found)
    {
        Console.WriteLine($"{d.Address}  {string.Join(' ', d.XAddrs)}");
        foreach (var s in d.Scopes.Where(s => s.Contains("/name/", StringComparison.Ordinal) || s.Contains("/hardware/", StringComparison.Ordinal)))
        {
            Console.WriteLine($"    {Uri.UnescapeDataString(s)}");
        }
    }

    return 0;
}

static async Task<int> Probe(Dictionary<string, string> opt, CancellationToken ct)
{
    var host = Require(opt, "host");
    var user = opt.GetValueOrDefault("user", "admin");
    var pass = Environment.GetEnvironmentVariable("APG_PASS");
    var report = new Dictionary<string, object?>(StringComparer.Ordinal) { ["host"] = host, ["at"] = DateTimeOffset.Now };

    // 1. Cổng thường gặp: 80 HTTP/ISAPI/ONVIF, 554 RTSP, 8000 SDK Hikvision/Ezviz, 37777 Dahua, 2020 ONVIF vài hãng.
    var ports = new Dictionary<int, bool>();
    foreach (var p in new[] { 80, 443, 554, 8000, 8080, 8899, 2020, 37777 })
    {
        ports[p] = await PortOpen(host, p, ct);
        Console.WriteLine($"cổng {p,-6} {(ports[p] ? "MỞ" : "đóng")}");
    }

    report["ports"] = ports.Where(kv => kv.Value).Select(kv => kv.Key).ToArray();

    // 2. ISAPI (Hikvision và nhiều đời Ezviz).
    if (ports[80])
    {
        using var http = NvrHttpClient.Create(new Uri($"http://{host}"), user, pass);
        http.Timeout = TimeSpan.FromSeconds(8);
        foreach (var path in new[] { "/ISAPI/System/deviceInfo", "/ISAPI/Event/capabilities", "/ISAPI/Event/triggers", "/cgi-bin/magicBox.cgi?action=getSystemInfo" })
        {
            var (status, body) = await TryGet(http, path, ct);
            Console.WriteLine($"GET {path} -> {status}");
            if (status == 200)
            {
                Console.WriteLine(Indent(Truncate(body, 1500)));
            }

            report[$"http {path}"] = new { status, body = status == 200 ? body : null };
        }
    }

    // 3. ONVIF.
    foreach (var p in new[] { 80, 8899, 2020, 8080 }.Where(p => ports[p]))
    {
        using var http = new HttpClient { BaseAddress = new Uri($"http://{host}:{p}"), Timeout = TimeSpan.FromSeconds(8) };
        var onvif = new OnvifSoap(http, user, pass);
        try
        {
            var info = await onvif.GetDeviceInformationAsync(ct);
            Console.WriteLine($"ONVIF :{p} " + string.Join(", ", info.Select(kv => $"{kv.Key}={kv.Value}")));
            var profiles = await onvif.GetProfilesAsync(ct);
            var streams = new List<object>();
            foreach (var pr in profiles)
            {
                var uri = await onvif.GetStreamUriAsync(pr.Token, ct);
                Console.WriteLine($"    profile {pr.Token} {pr.Name} {pr.Width}x{pr.Height} {uri}");
                streams.Add(new { pr.Token, pr.Name, pr.Width, pr.Height, uri = uri.ToString() });
            }

            report[$"onvif:{p}"] = new { info, streams };
            break;
        }
        catch (Exception ex) when (ex is OnvifFaultException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            Console.WriteLine($"ONVIF :{p} -> {ex.Message}");
            report[$"onvif:{p}"] = new { error = ex.Message };
        }
    }

    // 4. RTSP qua ffprobe, thử các đường dẫn hay gặp (Ezviz: /H.264 và /Streaming/Channels/102).
    if (ports[554])
    {
        var rtsp = new List<object>();
        foreach (var path in new[] { "/Streaming/Channels/102", "/Streaming/Channels/101", "/H.264", "/h264_stream", "/ch1/sub", "/cam/realmonitor?channel=1&subtype=1" })
        {
            var url = $"rtsp://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(pass ?? "")}@{host}:554{path}";
            var (ok, info) = await FfProbe(url, ct);
            Console.WriteLine($"RTSP {path,-40} {(ok ? info : "không mở được")}");
            rtsp.Add(new { path, ok, info = ok ? info : null });
            if (ok && path.Contains("102", StringComparison.Ordinal))
            {
                break; // đã có sub stream
            }
        }

        report["rtsp"] = rtsp;
    }

    var file = $"probe-{host}-{DateTime.Now:yyyyMMdd-HHmmss}.json";
    await File.WriteAllTextAsync(file, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), ct);
    Console.WriteLine($"\nĐã ghi {file} (không chứa mật khẩu).");
    return 0;
}

static async Task<int> Watch(Dictionary<string, string> opt, CancellationToken ct)
{
    var (http, protocol, options) = Connect(opt);
    using (http)
    {
        var sub = new NvrEventSubscription(http, protocol, opt["host"], options,
            onStatus: s => Console.WriteLine($"[{s.At:HH:mm:ss}] trạng thái: {s.Status} {s.Detail}"));
        await foreach (var e in sub.EventsAsync(ct))
        {
            Console.WriteLine($"[{e.TsReceived.ToLocalTime():HH:mm:ss}] kênh {e.Channel} {e.Kind} {e.State} {e.Target} rule={e.RuleId} dir={e.Direction}");
        }
    }

    return 0;
}

static async Task<int> Record(Dictionary<string, string> opt, CancellationToken ct)
{
    var (http, protocol, _) = Connect(opt);
    var minutes = double.Parse(opt.GetValueOrDefault("minutes", "10"), CultureInfo.InvariantCulture);
    var outFile = opt.GetValueOrDefault("out", $"{protocol.Vendor}-{opt["host"]}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
    using (http)
    using (var window = CancellationTokenSource.CreateLinkedTokenSource(ct))
    {
        window.CancelAfter(TimeSpan.FromMinutes(minutes));
        using var resp = await http.GetAsync(new Uri(protocol.EventsPath, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, ct);
        Console.WriteLine($"HTTP {(int)resp.StatusCode}, Content-Type: {resp.Content.Headers.ContentType}");
        if (!resp.IsSuccessStatusCode)
        {
            return 2;
        }

        await File.WriteAllTextAsync(outFile + ".meta.json", JsonSerializer.Serialize(new
        {
            vendor = protocol.Vendor,
            path = protocol.EventsPath,
            contentType = resp.Content.Headers.ContentType?.ToString(),
            started = DateTimeOffset.Now,
            minutes,
        }), ct);

        var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(outFile);
        var buf = new byte[16 * 1024];
        long total = 0;
        try
        {
            int n;
            while ((n = await src.ReadAsync(buf, window.Token)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                total += n;
                Console.Write($"\rđã ghi {total:N0} byte");
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // hết thời gian ghi
        }

        Console.WriteLine($"\nXong: {outFile}. Hãy xóa MAC/serial thật trước khi đưa vào tests/fixtures.");
    }

    return 0;
}

static (HttpClient Http, IEventProtocol Protocol, EventStreamOptions Options) Connect(Dictionary<string, string> opt)
{
    var host = Require(opt, "host");
    var vendor = opt.GetValueOrDefault("vendor", "hikvision");
    IEventProtocol protocol = string.Equals(vendor, "dahua", StringComparison.OrdinalIgnoreCase) ? DahuaProtocol.Instance : HikvisionProtocol.Instance;
    var options = protocol is DahuaProtocol ? EventStreamOptions.ForDahua() : EventStreamOptions.ForHikvision();
    var http = NvrHttpClient.Create(new Uri($"http://{host}"), opt.GetValueOrDefault("user", "admin"), Environment.GetEnvironmentVariable("APG_PASS"));
    return (http, protocol, options);
}

static async Task<bool> PortOpen(string host, int port, CancellationToken ct)
{
    using var tcp = new TcpClient();
    using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
    t.CancelAfter(TimeSpan.FromSeconds(1.5));
    try
    {
        await tcp.ConnectAsync(host, port, t.Token);
        return true;
    }
    catch (Exception ex) when (ex is SocketException or OperationCanceledException)
    {
        ct.ThrowIfCancellationRequested();
        return false;
    }
}

static async Task<(int Status, string Body)> TryGet(HttpClient http, string path, CancellationToken ct)
{
    try
    {
        using var r = await http.GetAsync(new Uri(path, UriKind.Relative), ct);
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct));
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        ct.ThrowIfCancellationRequested();
        return (0, ex.Message);
    }
}

static async Task<(bool Ok, string Info)> FfProbe(string url, CancellationToken ct)
{
    var psi = new ProcessStartInfo("ffprobe",
        ["-v", "error", "-rtsp_transport", "tcp", "-timeout", "5000000", "-select_streams", "v:0",
         "-show_entries", "stream=codec_name,width,height,avg_frame_rate", "-of", "csv=p=0", url])
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    try
    {
        using var p = Process.Start(psi)!;
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(TimeSpan.FromSeconds(12));
        var stdout = await p.StandardOutput.ReadToEndAsync(t.Token);
        await p.WaitForExitAsync(t.Token);
        return (p.ExitCode == 0 && stdout.Trim().Length > 0, stdout.Trim());
    }
    catch (System.ComponentModel.Win32Exception)
    {
        return (false, "không có ffprobe trên PATH");
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
        return (false, "quá thời gian");
    }
}

static string Require(Dictionary<string, string> opt, string key) =>
    opt.TryGetValue(key, out var v) ? v : throw new ArgumentException($"thiếu --{key}", nameof(opt));

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < a.Length - 1; i++)
    {
        if (a[i].StartsWith("--", StringComparison.Ordinal))
        {
            d[a[i][2..]] = a[++i];
        }
    }

    return d;
}

static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";

static string Indent(string s) => "    " + s.Replace("\n", "\n    ", StringComparison.Ordinal);
