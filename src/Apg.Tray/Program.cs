using System.Diagnostics;
using System.Media;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Apg.Core.Client;

namespace Apg.Tray;

/// <summary>
/// apg-tray: biểu tượng khay, chuông quầy, toast, và báo động khi dịch vụ apg-edge chết (docs/tech/01 mục 1.2).
/// Nối WebSocket <c>ws://127.0.0.1:8640/api/v1/stream</c> bằng token vai trò tray lấy từ <c>/auth/local-tray</c>.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // OB-4: "--open-setup" (shortcut "Cài đặt AI Parking Guard" trên Desktop) mở trang cài đặt; nếu khay đã chạy thì mở rồi thoát.
        var openSetup = args.Contains("--open-setup", StringComparer.Ordinal);
        var baseUrl = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))?.TrimEnd('/') ?? "http://127.0.0.1:8640";
        using var mutex = new Mutex(true, @"Local\apg-tray", out var first);
        if (!first)
        {
            if (openSetup)
            {
                TrayContext.OpenUrl(new Uri(new Uri(baseUrl), "/setup"));
            }

            return; // đã có một tray đang chạy trong phiên này
        }

        ApplicationConfiguration.Initialize();
        using var ctx = new TrayContext(new Uri(baseUrl), openSetup);
        Application.Run(ctx);
    }
}

internal sealed class TrayContext : ApplicationContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Uri _base;
    private readonly NotifyIcon _icon;
    private readonly TrayLogic _logic = new(TimeProvider.System);
    private readonly SynchronizationContext _ui;
    private readonly CancellationTokenSource _stop = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    private readonly Dictionary<TraySound, byte[]> _sounds = Enum.GetValues<TraySound>().ToDictionary(s => s, Tones.Wav);
    private readonly string _tokenPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIParkingGuard", "tray.token");
    private string? _lastToastAlert;

    public TrayContext(Uri baseUrl, bool openSetup = false)
    {
        _base = baseUrl;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Mở màn quầy", null, (_, _) => OpenCounter());
        menu.Items.Add("Cài đặt AI Parking Guard", null, (_, _) => OpenUrl(new Uri(_base, "/setup")));
        menu.Items.Add("Đang kiểm tra cảnh báo mới nhất", null, (_, _) => _ = AckLatestAsync());
        menu.Items.Add("Thử chuông", null, (_, _) => Play(TraySound.Alert));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Thoát khay (dịch vụ vẫn chạy)", null, (_, _) => ExitThread());
        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = "AI Parking Guard: đang kết nối",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenCounter();
        _icon.BalloonTipClicked += (_, _) => OpenCounter();
        _tick.Tick += (_, _) => Apply(_logic.Tick());
        _tick.Start();
        _ = Task.Run(() => RunAsync(_stop.Token));
        _ = Task.Run(() => FirstRunAsync(openSetup, _stop.Token));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stop.Cancel();
            _tick.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _stop.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var token = await TokenAsync(ct).ConfigureAwait(false);
                using var ws = new ClientWebSocket();
                var wsUri = new UriBuilder(_base) { Scheme = string.Equals(_base.Scheme, "https", StringComparison.Ordinal) ? "wss" : "ws", Path = "/api/v1/stream", Query = "token=" + Uri.EscapeDataString(token) }.Uri;
                await ws.ConnectAsync(wsUri, ct).ConfigureAwait(false);
                Post(_logic.OnConnected());
                delay = TimeSpan.FromSeconds(1);
                using var ping = new PeriodicTimer(TimeSpan.FromSeconds(15));
                var pinger = Task.Run(async () =>
                {
                    while (await ping.WaitForNextTickAsync(ct).ConfigureAwait(false) && ws.State == WebSocketState.Open)
                    {
                        await ws.SendAsync("{\"type\":\"ping\"}"u8.ToArray(), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                    }
                }, ct);

                var buf = new byte[64 * 1024];
                var sb = new StringBuilder();
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }

                    sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    if (r.EndOfMessage)
                    {
                        Post(_logic.OnMessage(sb.ToString()));
                        sb.Clear();
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                TryDeleteToken();
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException)
            {
                if (ex is WebSocketException { Message: var m } && m.Contains("401", StringComparison.Ordinal))
                {
                    TryDeleteToken(); // token bị thu hồi: lấy token mới ở lần sau
                }
            }

            Post(_logic.OnDisconnected());
            await Task.Delay(delay, ct).ConfigureAwait(false);
            delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
        }
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (File.Exists(_tokenPath))
        {
            return (await File.ReadAllTextAsync(_tokenPath, ct).ConfigureAwait(false)).Trim();
        }

        using var http = new HttpClient { BaseAddress = _base, Timeout = TimeSpan.FromSeconds(5) };
        using var resp = await http.PostAsync(new Uri("/api/v1/auth/local-tray", UriKind.Relative), null, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>(Json, ct).ConfigureAwait(false);
        var token = doc.GetProperty("token").GetString() ?? throw new IOException("không có token");
        Directory.CreateDirectory(Path.GetDirectoryName(_tokenPath)!);
        await File.WriteAllTextAsync(_tokenPath, token, ct).ConfigureAwait(false);
        return token;
    }

    private void TryDeleteToken()
    {
        try
        {
            File.Delete(_tokenPath);
        }
        catch (IOException)
        {
            // để lần sau
        }
    }

    private async Task AckLatestAsync()
    {
        try
        {
            await AckCoreAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            _icon.ShowBalloonTip(3000, "Không gửi được", "Mở màn quầy để xử lý.", ToolTipIcon.Warning);
        }
    }

    private async Task AckCoreAsync()
    {
        if (_logic.LatestAlertId is not { } id || !File.Exists(_tokenPath))
        {
            _icon.ShowBalloonTip(3000, "Không có cảnh báo mới", "Chưa có cảnh báo nào chờ kiểm tra.", ToolTipIcon.Info);
            return;
        }

        using var http = new HttpClient { BaseAddress = _base, Timeout = TimeSpan.FromSeconds(5) };
        http.DefaultRequestHeaders.Authorization = new("Bearer", (await File.ReadAllTextAsync(_tokenPath).ConfigureAwait(true)).Trim());
        http.DefaultRequestHeaders.Add("Idempotency-Key", "tray-ack-" + id);
        using var resp = await http.PostAsync(new Uri($"/api/v1/alerts/{id}/ack", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json")).ConfigureAwait(true);
        _icon.ShowBalloonTip(3000, resp.IsSuccessStatusCode ? "Đã nhận" : "Không gửi được", resp.IsSuccessStatusCode ? "Mọi máy đã thấy có người đang ra xem." : "Mở màn quầy để xử lý.", ToolTipIcon.Info);
    }

    private void Post(IReadOnlyList<TrayAction> actions)
    {
        if (actions.Count > 0)
        {
            _ui.Post(_ => Apply(actions), null);
        }
    }

    private void Apply(IReadOnlyList<TrayAction> actions)
    {
        foreach (var a in actions)
        {
            switch (a)
            {
                case PlayTraySound p:
                    Play(p.Sound);
                    break;
                case ShowToast t when !string.Equals(t.AlertId, _lastToastAlert, StringComparison.Ordinal) || t.AlertId is null:
                    _lastToastAlert = t.AlertId;
                    _icon.ShowBalloonTip(8000, t.Title, t.Text, t.AlertId is null && _logic.Down ? ToolTipIcon.Error : ToolTipIcon.Warning);
                    break;
                case SetTrayState s:
                    _icon.Text = s.Tooltip.Length > 63 ? s.Tooltip[..63] : s.Tooltip;
                    _icon.Icon = s.Connected ? SystemIcons.Shield : SystemIcons.Error;
                    break;
            }
        }
    }

    private void Play(TraySound s)
    {
        // Phát qua WinMM (SoundPlayer) từ bộ nhớ: không cần file âm thanh, không cần NAudio.
        var player = new SoundPlayer(new MemoryStream(_sounds[s]));
        player.Play();
    }

    private void OpenCounter() => OpenUrl(new Uri(_base, "/counter"));

    public static void OpenUrl(Uri url) =>
        Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true })?.Dispose();

    /// <summary>
    /// OB-4 (docs/tech/10 mục 10.3, màn 0): sau khi cài, khay chạy ngay (MSI LaunchTray). Chờ dịch vụ lên (tối đa 2 phút); nếu máy
    /// chưa có chủ quán, hoặc được gọi với <c>--open-setup</c>, mở trình duyệt tới <c>/setup</c> để chủ quán bắt đầu luôn.
    /// </summary>
    private async Task FirstRunAsync(bool force, CancellationToken ct)
    {
        using var http = new HttpClient { BaseAddress = _base, Timeout = TimeSpan.FromSeconds(3) };
        for (var i = 0; i < 60 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                var s = await http.GetFromJsonAsync<SetupStatus>("/api/v1/setup/status", Json, ct).ConfigureAwait(false);
                if (force || s is { HasOwner: false })
                {
                    OpenUrl(new Uri(_base, "/setup"));
                }

                return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
        }
    }

    private sealed record SetupStatus(bool HasOwner);
}
