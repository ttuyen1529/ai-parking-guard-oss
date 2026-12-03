using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apg.Core.Parking;
using Apg.Edge.Api;
using Apg.Edge.Db;

namespace Apg.Edge.Engine;

/// <summary>
/// Khởi động và giám sát một tiến trình <c>apg-vision serve</c> cho mỗi camera bãi xe bật AI, đã hiệu chỉnh và có
/// <c>stream_url</c> (TUY-115, docs/tech/01 mục 1.3). Tiến trình chết thì báo suy giảm và khởi động lại sau 2 s, tăng dần tới 30 s.
/// Gửi trạng thái giám sát/xếp xe/camera cửa mỗi 5 s và các lần ra cửa từ đầu ghi; nhận vé, lượt rời, ô, số liệu.
/// </summary>
public sealed class VisionSupervisor(
    EdgeOptions options, DeviceStore devices, ZoneStore zones, CalibrationStore calibration, TicketStore tickets, SiteStore site,
    GuardEngine engine, AuthStore auth, Media.MediaService media, TimeProvider time, ILogger<VisionSupervisor> log) : BackgroundService
{
    private readonly Dictionary<string, Worker> _workers = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> RunningCameras
    {
        get
        {
            lock (_workers)
            {
                return [.. _workers.Where(w => w.Value.Process is { HasExited: false }).Select(w => w.Key)];
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Vision.Enabled)
        {
            return;
        }

        engine.DoorExitRecorded = OnDoorExit;
        engine.NvrEventOnCamera = OnNvrEvent;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            var tick = 0;
            do
            {
                if (tick++ % 5 == 0)
                {
                    Reconcile();
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // dừng dịch vụ
        }
        finally
        {
            engine.DoorExitRecorded = null;
            engine.NvrEventOnCamera = null;
            lock (_workers)
            {
                foreach (var w in _workers.Values)
                {
                    w.Stop();
                }

                _workers.Clear();
            }
        }
    }

    /// <summary>Camera cần chạy AI: bãi xe, bật, bật AI, đã hiệu chỉnh, có URL luồng.</summary>
    public IReadOnlyList<DeviceStore.CameraRow> Desired() =>
        [.. devices.Cameras().Where(c => c.Enabled && c.AiEnabled && c.RoleEnum == Core.Schedule.CameraRole.Parking
            && !string.IsNullOrWhiteSpace(c.StreamUrl) && engine.IsCalibrated(c.Id))];

    private void Reconcile()
    {
        var desired = Desired().ToDictionary(c => c.Id, StringComparer.Ordinal);
        lock (_workers)
        {
            foreach (var id in _workers.Keys.Where(k => !desired.ContainsKey(k)).ToList())
            {
                _workers[id].Stop();
                _workers.Remove(id);
                engine.SetComponentStatus($"vision.{id}", ComponentStatus.Ok, null, null);
            }

            var doorHealthy = devices.Cameras().Where(c => c.RoleEnum == Core.Schedule.CameraRole.Door && c.Enabled).All(c => c.Status is not "offline");
            var staffMode = site.GetStaffMode().Active;
            foreach (var cam in desired.Values)
            {
                if (!_workers.TryGetValue(cam.Id, out var w))
                {
                    _workers[cam.Id] = w = new Worker(cam.Id);
                }

                if (w.Process is null or { HasExited: true })
                {
                    if (!w.Finished && time.GetUtcNow() >= w.NextStart && AutoconfigReady())
                    {
                        Start(w, cam);
                    }

                    continue;
                }

                w.Send(new VisionIn("state", Armed: engine.IsArmed(cam), StaffMode: staffMode, DoorCameraHealthy: doorHealthy));
                SendStaff(w);
            }
        }
    }

    private void Start(Worker w, DeviceStore.CameraRow cam)
    {
        try
        {
            var dir = Path.Combine(options.DataDir, "vision");
            Directory.CreateDirectory(dir);
            var layoutPath = Path.Combine(dir, $"{cam.Id}.layout.json");
            var hg = calibration.ImageToGround(cam.Id) ?? throw new InvalidOperationException("chưa hiệu chỉnh");
            File.WriteAllText(layoutPath, BuildLayout(cam.Id, hg.Matrix, zones.ForCamera(cam.Id), zones.DoorRules()).ToJsonString());

            // Vé còn mở từ lần chạy trước không còn ai theo dõi: đóng, rồi đánh số tiếp trong ngày.
            var closed = tickets.CloseOpenTickets(cam.Id, time.GetUtcNow());
            var nextNo = tickets.NextDisplayNo(cam.Id, time.GetUtcNow());

            var (cmd, prefix) = Command();
            var psi = new ProcessStartInfo(cmd)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
                CreateNoWindow = true,
            };
            foreach (var a in prefix.Concat(["serve", "--camera", cam.Id, "--layout", layoutPath, "--models", ModelsDir(), "--hwaccel", options.Vision.HwAccel,
                "--cpu-limit", options.Vision.CpuLimitPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)]))
            {
                psi.ArgumentList.Add(a);
            }

            // Bộ đệm clip 10 s trước/sau lượt rời. Nguồn file (dev) thì đọc theo giờ thật để bộ đệm khớp đồng hồ.
            psi.ArgumentList.Add("--clips");
            psi.ArgumentList.Add(Path.Combine(dir, cam.Id));
            if (!cam.StreamUrl!.StartsWith("rtsp", StringComparison.OrdinalIgnoreCase))
            {
                psi.ArgumentList.Add("--realtime");
            }

            if (ConfigPath() is { } cfg && File.Exists(cfg))
            {
                psi.ArgumentList.Add("--config");
                psi.ArgumentList.Add(cfg);
            }

            psi.Environment["APG_SOURCE"] = SourceUrl(cam);
            if (FfmpegDir() is { } ff)
            {
                psi.Environment["APG_FFMPEG"] = ff;
            }
            var p = Process.Start(psi) ?? throw new InvalidOperationException($"không chạy được {cmd}");
            w.Attach(p, cam.StreamUrl);
            w.Send(new VisionIn("state", Armed: engine.IsArmed(cam), StaffMode: site.GetStaffMode().Active, NextTicketNo: nextNo));
            _ = Task.Run(() => ReadStdout(w, p));
            _ = Task.Run(() => ReadStderr(cam.Id, p));
            log.LogInformation("apg-vision {Camera} chạy (pid {Pid}), đóng {Closed} vé cũ, số phiếu tiếp {No}", cam.Id, p.Id, closed, nextNo);
            engine.SetComponentStatus($"vision.{cam.Id}", ComponentStatus.Degraded, "vision_starting", "AI đang khởi động");
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Failed(w, cam.Id, "vision_start_failed", $"Không chạy được AI: {e.Message}");
        }
    }

    private async Task ReadStdout(Worker w, Process p)
    {
        try
        {
            while (await p.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                VisionOut? m;
                try
                {
                    m = VisionIpc.Read<VisionOut>(line);
                }
                catch (JsonException e)
                {
                    log.LogWarning("apg-vision {Camera}: dòng không đọc được ({Error})", w.CameraId, e.Message);
                    continue;
                }

                if (m is null)
                {
                    continue;
                }

                switch (m.Type)
                {
                    case "hello":
                        log.LogInformation("apg-vision {Camera}: {Message}", w.CameraId, m.Message);
                        break;
                    case "stats":
                        w.LastStats = m.Stats;
                        w.Failures = 0;
                        engine.SetComponentStatus($"vision.{w.CameraId}", ComponentStatus.Ok, null, null);
                        break;
                    case "error":
                        log.LogWarning("apg-vision {Camera}: {Message}", w.CameraId, m.Message);
                        break;
                    case "eof":
                        // Nguồn file (dev, test) đọc hết thì thôi, không phát lại; RTSP không bao giờ hết.
                        w.Finished = !(w.Source?.StartsWith("rtsp", StringComparison.OrdinalIgnoreCase) ?? false);
                        log.LogInformation("apg-vision {Camera}: hết nguồn ({Message})", w.CameraId, m.Message);
                        break;
                    default:
                        await engine.OnVisionAsync(m with { CameraId = w.CameraId }).ConfigureAwait(false);
                        break;
                }
            }

            await p.WaitForExitAsync().ConfigureAwait(false);
            if (w.Stopping || w.Finished)
            {
                engine.SetComponentStatus($"vision.{w.CameraId}", ComponentStatus.Ok, null, null);
                return;
            }

            Failed(w, w.CameraId, "vision_exited", $"AI dừng (mã {p.ExitCode}), sẽ chạy lại");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
            Failed(w, w.CameraId, "vision_exited", $"Mất kết nối AI: {e.Message}");
        }
    }

    private async Task ReadStderr(string cameraId, Process p)
    {
        try
        {
            while (await p.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                log.LogInformation("apg-vision {Camera} stderr: {Line}", cameraId, line);
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // tiến trình đã dừng
        }
    }

    private void Failed(Worker w, string cameraId, string code, string message)
    {
        w.Failures++;
        var delay = Math.Min(options.Vision.MaxRestartDelaySeconds, options.Vision.RestartDelaySeconds * Math.Pow(2, Math.Max(0, w.Failures - 1)));
        w.NextStart = time.GetUtcNow().AddSeconds(delay);
        log.LogWarning("apg-vision {Camera}: {Message} (chạy lại sau {Delay} s)", cameraId, message, delay);
        engine.SetComponentStatus($"vision.{cameraId}", ComponentStatus.Down, code, message);
    }

    /// <summary>
    /// TUY-123: gửi ảnh ngoại hình của nhân viên đang trong ca cho apg-vision khi danh sách đổi. Ảnh được giải mã ra file tạm trong
    /// thư mục vision của camera; apg-vision tính embedding OSNet (chỉ giữ trong RAM) rồi xóa file.
    /// </summary>
    private void SendStaff(Worker w)
    {
        var onShift = auth.Staff().Where(s => s is { Active: true, OnShift: true })
            .Select(s => (s.Id, Photos: media.RowsFor("staff", s.Id).Where(m => m.Kind is "ref_image").ToList()))
            .Where(s => s.Photos.Count > 0)
            .ToList();
        var sig = string.Join(",", onShift.SelectMany(s => s.Photos.Select(p => p.Id)));
        if (string.Equals(sig, w.StaffSignature, StringComparison.Ordinal))
        {
            return;
        }

        var dir = Path.Combine(options.DataDir, "vision", w.CameraId, "staff");
        Directory.CreateDirectory(dir);
        var refs = new List<StaffRef>();
        foreach (var (id, photos) in onShift)
        {
            var files = new List<string>();
            foreach (var p in photos)
            {
                if (media.Open(p.Id) is { } bytes)
                {
                    var f = Path.Combine(dir, $"{p.Id}.jpg");
                    File.WriteAllBytes(f, bytes);
                    files.Add(f);
                }
            }

            refs.Add(new StaffRef(id, files));
        }

        w.Send(new VisionIn("staff", Staff: refs));
        w.StaffSignature = sig;
        log.LogInformation("apg-vision {Camera}: gửi ảnh {Count} nhân viên đang trong ca", w.CameraId, refs.Count);
    }

    private void OnDoorExit(DoorExit exit)
    {
        lock (_workers)
        {
            foreach (var w in _workers.Values)
            {
                // Người vừa ra cửa có thể sắp lấy xe: đánh thức mọi camera bãi xe.
                w.Send(new VisionIn("door_exit", DoorCameraId: exit.CameraId, Ts: exit.Ts, Source: exit.Source));
                w.Send(new VisionIn("wake"));
            }
        }
    }

    private void OnNvrEvent(string cameraId)
    {
        lock (_workers)
        {
            if (_workers.TryGetValue(cameraId, out var w))
            {
                w.Send(new VisionIn("wake"));
            }
        }
    }

    /// <summary>URL luồng cho apg-vision: RTSP thì chèn tài khoản của đầu ghi (không lưu mật khẩu trong URL); file thì giữ nguyên.</summary>
    private string SourceUrl(DeviceStore.CameraRow cam)
    {
        var url = cam.StreamUrl!;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("rtsp" or "rtsps") || u.UserInfo.Length > 0)
        {
            return url;
        }

        var dev = devices.Device(cam.DeviceId);
        if (dev is null)
        {
            return url;
        }

        var b = new UriBuilder(u) { UserName = Uri.EscapeDataString(dev.Username), Password = Uri.EscapeDataString(devices.Password(dev)) };
        return b.Uri.ToString();
    }

    private (string Cmd, string[] Prefix) Command()
    {
        if (options.Vision.Command is { Length: > 0 } c)
        {
            return (c, options.Vision.PrefixArgs);
        }

        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "apg-vision.exe" : "apg-vision");
        return File.Exists(exe) ? (exe, []) : throw new InvalidOperationException($"không thấy {exe} (đặt Apg:Vision:Command)");
    }

    private string ModelsDir() => options.Vision.ModelsDir ?? Path.Combine(AppContext.BaseDirectory, "models");

    /// <summary>FFmpeg LGPL bộ cài chép vào <c>ffmpeg\</c> cạnh apg-edge; dev thì dùng PATH/APG_FFMPEG của máy.</summary>
    private static string? FfmpegDir()
    {
        var d = Path.Combine(AppContext.BaseDirectory, "ffmpeg");
        return File.Exists(Path.Combine(d, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")) ? d : null;
    }

    private Task? _autoconfig;

    /// <summary>
    /// Lần đầu có camera bật AI mà chưa có vision-config.json: chạy <c>apg-vision autoconfig</c> (TUY-117) trên ảnh mẫu đi kèm mô hình
    /// (<c>models/reference-images</c>) để chọn thiết bị/fps/ReID cho máy này. Chạy nền; trả true khi đã có cấu hình hoặc không làm được.
    /// </summary>
    private bool AutoconfigReady()
    {
        var cfg = ConfigPath();
        var images = Path.Combine(ModelsDir(), "reference-images");
        if (cfg is null || File.Exists(cfg) || !Directory.Exists(images))
        {
            return true;
        }

        _autoconfig ??= Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cfg)!);
                var (cmd, prefix) = Command();
                var psi = new ProcessStartInfo(cmd) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in prefix.Concat(["autoconfig", "--models", ModelsDir(), "--images", images, "--out", cfg]))
                {
                    psi.ArgumentList.Add(a);
                }

                if (FfmpegDir() is { } ff)
                {
                    psi.Environment["APG_FFMPEG"] = ff;
                }

                engine.SetComponentStatus("vision.autoconfig", ComponentStatus.Degraded, "vision_autoconfig", "Đang đo máy để chọn cấu hình AI");
                using var p = Process.Start(psi)!;
                var stderr = p.StandardError.ReadToEndAsync();
                var outText = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                log.LogInformation("apg-vision autoconfig (mã {Code}): {Out} {Err}", p.ExitCode, outText.Trim(), stderr.Result.Trim());
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
            {
                log.LogWarning("Không chạy được apg-vision autoconfig: {Error}", e.Message);
            }
            finally
            {
                engine.SetComponentStatus("vision.autoconfig", ComponentStatus.Ok, null, null);
            }
        });
        return _autoconfig.IsCompleted;
    }

    private string? ConfigPath() => options.Vision.ConfigPath ?? Path.Combine(options.ConfigDir, "vision-config.json");

    /// <summary>
    /// Layout (mét) cho apg-vision từ vùng đã vẽ: ô đỗ, vạch ra, vạch cửa (points_ground), quy tắc cửa của đầu ghi,
    /// và homography ảnh → mặt đất. Id ô là id của zone, nên vé ghi đúng <c>ticket.slot_id</c>.
    /// </summary>
    public static JsonObject BuildLayout(string cameraId, IReadOnlyList<double> imageToGround, IReadOnlyList<ZoneDto> zones, IReadOnlyList<DoorRule> doorRules)
    {
        ArgumentNullException.ThrowIfNull(imageToGround);
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(doorRules);
        static JsonArray P(double[] p) => [p[0], p[1]];
        JsonArray Lines(string kind) => [.. zones.Where(z => string.Equals(z.Kind, kind, StringComparison.Ordinal) && z.PointsGround is { Length: >= 2 })
            .Select(z => (JsonNode)new JsonObject { ["id"] = z.Id, ["a"] = P(z.PointsGround![0]), ["b"] = P(z.PointsGround[1]), ["out"] = z.OutDirection ?? "right" })];
        return new JsonObject
        {
            ["camera_id"] = cameraId,
            ["homography"] = new JsonArray([.. imageToGround.Select(v => (JsonNode?)v)]),
            ["slots"] = new JsonArray([.. zones.Where(z => string.Equals(z.Kind, "slot", StringComparison.Ordinal) && z.PointsGround is { Length: >= 3 })
                .Select(z => (JsonNode?)new JsonObject { ["id"] = z.Id, ["polygon"] = new JsonArray([.. z.PointsGround!.Select(p => (JsonNode?)P(p))]) })]),
            ["exits"] = Lines("exit_line"),
            ["door_lines"] = Lines("door_line"),
            // Che riêng tư theo toạ độ ảnh (0..1): apg-vision tô đen ngay sau giải mã và trong clip.
            ["privacy_masks"] = new JsonArray([.. zones.Where(z => string.Equals(z.Kind, "privacy_mask", StringComparison.Ordinal) && z.PointsImg.Length >= 3)
                .Select(z => (JsonNode?)new JsonArray([.. z.PointsImg.Select(p => (JsonNode?)P(p))]))]),
            ["door_rules"] = new JsonArray([.. doorRules.Select(r => (JsonNode?)new JsonObject
            {
                ["camera_id"] = r.CameraId,
                ["rule_id"] = r.NvrRuleId,
                ["out"] = r.OutDirection switch
                {
                    Core.Events.LineDirection.AToB => "a_to_b",
                    Core.Events.LineDirection.BToA => "b_to_a",
                    _ => "both",
                },
            })]),
        };
    }

    private sealed class Worker(string cameraId)
    {
        private readonly Lock _gate = new();

        public string CameraId { get; } = cameraId;

        public Process? Process { get; private set; }

        public int Failures { get; set; }

        public DateTimeOffset NextStart { get; set; }

        public VisionStats? LastStats { get; set; }

        /// <summary>Danh sách media ảnh nhân viên đã gửi (để chỉ gửi lại khi đổi ca hoặc đổi ảnh).</summary>
        public string? StaffSignature { get; set; }

        public string? Source { get; private set; }

        public bool Finished { get; set; }

        public bool Stopping { get; private set; }

        public void Attach(Process p, string? source)
        {
            Process = p;
            StaffSignature = null;
            Source = source;
        }

        public void Send(VisionIn m)
        {
            lock (_gate)
            {
                try
                {
                    if (Process is { HasExited: false } p)
                    {
                        p.StandardInput.WriteLine(VisionIpc.Write(m));
                        p.StandardInput.Flush();
                    }
                }
                catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
                {
                    // tiến trình vừa chết; ReadStdout sẽ báo và hẹn chạy lại
                }
            }
        }

        public void Stop()
        {
            Stopping = true;
            Send(new VisionIn("stop"));
            if (Process is not { } p)
            {
                return;
            }

            try
            {
                p.StandardInput.Close();
                if (!p.WaitForExit(3000))
                {
                    p.Kill(entireProcessTree: true);
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // đã dừng
            }
        }
    }
}
