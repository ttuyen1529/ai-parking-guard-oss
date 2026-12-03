using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Apg.Core;
using Apg.Core.Parking;
using Apg.Core.Schedule;
using Apg.Vision.Detection;
using Apg.Vision.Imaging;
using Apg.Vision.Pipeline;
using Apg.Vision.Reid;
using Apg.Vision.Video;

namespace Apg.Vision;

/// <summary>
/// <c>apg-vision serve</c>: tiến trình con của apg-edge cho một camera (TUY-115, docs/tech/01 mục 1.3). Nguồn lấy từ biến môi
/// trường <c>APG_SOURCE</c> (URL RTSP có mật khẩu không nằm trên dòng lệnh) hoặc <c>--source</c>. Ghi <see cref="VisionOut"/>
/// ra stdout, đọc <see cref="VisionIn"/> từ stdin, log ra stderr. Thời điểm luôn theo giờ Việt Nam tính từ lúc bắt đầu;
/// với file thì cộng PTS (đọc nhanh hơn thời gian thật, dùng cho test).
/// </summary>
internal static class VisionServe
{
    public static int Run(Cli o, string repo)
    {
        var camera = o.Get("camera") ?? throw new ArgumentException("Thiếu --camera", nameof(o));
        var source = Environment.GetEnvironmentVariable("APG_SOURCE") is { Length: > 0 } env ? env : o.Get("source") ?? throw new ArgumentException("Thiếu APG_SOURCE hoặc --source", nameof(o));
        var layoutPath = o.Get("layout") ?? throw new ArgumentException("Thiếu --layout", nameof(o));
        var models = o.Get("models", Path.Combine(repo, "models"));
        if (Models(o, camera) is not { } m)
        {
            return 3;
        }

        var (fps, device, prec, reidDevice, reidPrec, noReid) = m;
        LowerPriority();
        LimitCpu((int)o.Get("cpu-limit", 50.0));
        var live = source.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase);
        var layout = VisionLayout.Load(layoutPath);
        var mask = new PrivacyMask(layout.PrivacyMasks ?? []);
        var light = new LightingDetector();
        using var det = YoloxDetector.Open(Path.Combine(models, "yolox-tiny-coco", $"0.1.0-{prec}"), device);
        using var reid = noReid ? null : OsnetEmbedder.Open(Path.Combine(models, "osnet-x0_25-msmt17", $"0.1.0-{reidPrec ?? prec}"), reidDevice ?? device);
        var origin = Now();
        var realtime = o.Has("realtime");

        // Bộ đệm clip chỉ đúng khi nguồn chạy theo giờ thật (RTSP, hoặc file với --realtime).
        using var clips = o.Get("clips") is { } clipDir && (live || realtime) ? new ClipRecorder(source, clipDir, realtime) { Mask = mask } : null;
        clips?.Start();
        var jobs = new Queue<ClipJob>();
        var imgDir = o.Get("clips") is { } cd ? Path.Combine(cd, "img") : null;
        var pipe = new VisionPipeline(layout, fps, reid, origin, p => Ids.New(p))
        {
            OnImage = imgDir is null ? null : (kind, owner, img) => SaveImage(imgDir, camera, kind, owner, img),
            LocalAlerts = false,
            OnOutput = x =>
            {
                foreach (var m in VisionOut.From(camera, x))
                {
                    Emit(m.Type is "departure" ? m with { Lighting = light.Current } : m);
                }

                if (clips is not null && x is DepartureScored ds)
                {
                    // 10 s trước lúc xe bắt đầu ra + 10 s sau lúc qua vạch (docs/tech/02 mục 2.7); cắt khi đoạn cuối đã đóng.
                    jobs.Enqueue(new ClipJob(ds.DepartureId, ds.Departure.FirstOutAt.AddSeconds(-10), ds.Departure.CrossedAt.AddSeconds(10),
                        DateTimeOffset.UtcNow.AddSeconds(10 + (clips.SegmentSeconds * 1.5))));
                }
            },
        };
        Emit(new VisionOut("hello", origin, camera, Message: $"{det.Description}{(reid is null ? "" : ", ReID " + reid.Description)}, {fps} fps", Version: VisionIpc.Version));

        // stdin: tin điều khiển của apg-edge, áp dụng ở đầu mỗi khung (pipeline không an toàn đa luồng). stdin đóng = apg-edge chết.
        var inbox = new ConcurrentQueue<VisionIn>();
        using var cts = new CancellationTokenSource();
        StartReader(inbox, cts);

        // Mặc định giải mã CPU: đo 23/11/2026 trên Core Ultra 5 với H.264 960×540, d3d11va không giảm CPU (4,4–11 s so với 4,4–4,7 s)
        // vì phải chép khung về RAM rồi đổi sang BGR. Bật bằng --hwaccel d3d11va khi đo được lợi trên luồng thật (H.265, PC yếu).
        var hw = o.Get("hwaccel", "none");
        using var src = new FfmpegFrameSource(source, fps, o.Has("max-width") ? (int)o.Get("max-width", 0.0) : 960) { HwAccel = hw, Realtime = realtime };
        var gate = new ActivityGate { AlwaysActive = o.Has("no-idle") };
        var motion = new MotionDetector();
        var wall = Stopwatch.StartNew();
        var frameMs = new List<double>();
        var sw = new Stopwatch();
        long frames = 0, lastFrames = 0, lastActive = 0;
        double lastT = 0, lastStatsAt = 0;
        try
        {
            foreach (var f in src.Frames(cts.Token))
            {
                var t = live ? wall.Elapsed.TotalSeconds : f.Pts.TotalSeconds;
                Apply(pipe, gate, inbox, origin.AddSeconds(t), t, reid);
                sw.Restart();
                mask.Apply(f.Image); // che riêng tư ngay sau giải mã, trước chuyển động, AI và crop
                light.Update(f.Image);
                if (gate.ShouldInfer(t, motion.Update(f.Image)))
                {
                    var dets = det.Detect(f.Image, YoloxDetector.PipelineClasses);
                    pipe.OnFrame(t, f.Image, dets);
                    frameMs.Add(sw.Elapsed.TotalMilliseconds);
                }
                else
                {
                    pipe.Idle(t);
                }

                frames++;
                lastT = t;
                CutDue(clips, jobs, camera, waitAll: false);
                if (wall.Elapsed.TotalSeconds - lastStatsAt >= 10)
                {
                    var span = wall.Elapsed.TotalSeconds - lastStatsAt;
                    var activeShare = frames == lastFrames ? 0 : (gate.ActiveFrames - lastActive) / (double)(frames - lastFrames);
                    Emit(new VisionOut("stats", origin.AddSeconds(t), camera, Stats: Stats(frames, (frames - lastFrames) / span, frameMs, det.Description, reid?.Description)
                        with
                    { Active = gate.IsActive(t), ActiveFraction = Math.Round(activeShare, 3), HwAccel = hw }));
                    lastStatsAt = wall.Elapsed.TotalSeconds;
                    lastFrames = frames;
                    lastActive = gate.ActiveFrames;
                    frameMs.Clear();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // apg-edge đóng stdin hoặc gửi stop
        }

        if (!live && !cts.IsCancellationRequested)
        {
            pipe.Drain(lastT + 1, 90); // hết file: cho máy trạng thái ô/vé chạy hết
        }

        CutDue(clips, jobs, camera, waitAll: !cts.IsCancellationRequested);

        Emit(new VisionOut("eof", origin.AddSeconds(lastT), camera, Message: $"{frames} khung, {gate.ActiveFrames} qua detector"));
        return 0;
    }

    /// <summary>Thiết bị/mô hình/fps/ReID từ tham số và vision-config.json (autoconfig); null nếu cấu hình là events_only.</summary>
    private static (double Fps, string Device, string Prec, string? ReidDevice, string? ReidPrec, bool NoReid)? Models(Cli o, string camera)
    {
        var fps = o.Get("fps", 6.0);
        var device = o.Get("device", "CPU");
        var prec = o.Get("model", "int8");
        string? reidDevice = null, reidPrec = null;
        var noReid = o.Has("no-reid");
        if (o.Get("config") is { } cfgPath && File.Exists(cfgPath))
        {
            var cfg = JsonDocument.Parse(File.ReadAllText(cfgPath)).RootElement.GetProperty("config");
            if (cfg.GetProperty("mode").GetString() is not "vision")
            {
                Emit(new VisionOut("error", Now(), camera, Message: "vision-config.json: events_only, máy không đủ để chạy AI"));
                return null;
            }

            var d = cfg.GetProperty("detector");
            device = o.Get("device", d.GetProperty("device").GetString()!);
            prec = o.Get("model", d.GetProperty("model").GetString()!);
            fps = o.Get("fps", cfg.GetProperty("fps").GetDouble());
            noReid |= !cfg.GetProperty("reid_enabled").GetBoolean();
            if (cfg.GetProperty("reid") is { ValueKind: JsonValueKind.Object } r)
            {
                reidDevice = r.GetProperty("device").GetString();
                reidPrec = r.GetProperty("model").GetString();
            }
        }

        return (fps, device, prec, reidDevice, reidPrec, noReid);
    }

    /// <summary>Luồng đọc stdin: tin điều khiển vào hàng đợi; stdin đóng (apg-edge chết) thì hủy.</summary>
    private static void StartReader(ConcurrentQueue<VisionIn> inbox, CancellationTokenSource cts)
    {
        var reader = new Thread(() =>
        {
            while (Console.In.ReadLine() is { } line)
            {
                try
                {
                    if (VisionIpc.Read<VisionIn>(line) is { } m)
                    {
                        inbox.Enqueue(m);
                    }
                }
                catch (JsonException e)
                {
                    Console.Error.WriteLine($"apg-vision: bỏ tin stdin lỗi: {e.Message}");
                }
            }

            cts.Cancel();
        })
        { IsBackground = true };
        reader.Start();
    }

    /// <summary>Ghi ảnh JPEG (qua ffmpeg) rồi báo apg-edge; apg-edge mã hóa vào media và xóa file.</summary>
    private static void SaveImage(string dir, string camera, string kind, string owner, BgrImage img)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{owner}.{kind}.jpg");
            Snapshot.SaveJpeg(img, path);
            if (File.Exists(path))
            {
                Emit(new VisionOut("image", Now(), camera, ImageKind: kind, OwnerId: owner, ImagePath: Path.GetFullPath(path)));
            }
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"apg-vision: không ghi được ảnh {kind} của {owner}: {e.Message}");
        }
    }

    /// <summary>Embedding OSNet của ảnh ngoại hình nhân viên (TUY-123), rồi xóa file tạm. Không có ReID thì bỏ qua.</summary>
    private static Dictionary<string, List<float[]>> StaffGallery(IReadOnlyList<StaffRef> staff, OsnetEmbedder? reid)
    {
        var gallery = new Dictionary<string, List<float[]>>(StringComparer.Ordinal);
        foreach (var s in staff)
        {
            foreach (var path in s.Images)
            {
                try
                {
                    if (reid is not null && File.Exists(path))
                    {
                        if (!gallery.TryGetValue(s.Id, out var list))
                        {
                            gallery[s.Id] = list = [];
                        }

                        list.Add(reid.Embed(FfmpegFrameSource.ReadImage(path)));
                    }
                }
                catch (IOException e)
                {
                    Console.Error.WriteLine($"apg-vision: bỏ ảnh nhân viên {s.Id}: {e.Message}");
                }
                finally
                {
                    try
                    {
                        File.Delete(path);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }

        Console.Error.WriteLine($"apg-vision: {gallery.Count} nhân viên đang trong ca có ảnh ngoại hình");
        return gallery;
    }

    private sealed record ClipJob(string DepartureId, DateTimeOffset From, DateTimeOffset To, DateTimeOffset Due);

    /// <summary>Cắt các clip đã đến hạn (hoặc chờ hết, lúc kết thúc) và báo apg-edge đường dẫn file.</summary>
    private static void CutDue(ClipRecorder? clips, Queue<ClipJob> jobs, string camera, bool waitAll)
    {
        while (clips is not null && jobs.TryPeek(out var j) && (waitAll || DateTimeOffset.UtcNow >= j.Due))
        {
            if (DateTimeOffset.UtcNow < j.Due)
            {
                Thread.Sleep(j.Due - DateTimeOffset.UtcNow);
            }

            jobs.Dequeue();
            var outPath = Path.Combine(clips.Dir, "out", $"{j.DepartureId}.mp4");
            try
            {
                var n = clips.Cut(j.From, j.To, outPath);
                Emit(n > 0
                    ? new VisionOut("clip", j.To, camera, DepartureId: j.DepartureId, ClipPath: Path.GetFullPath(outPath), Message: $"{n} đoạn")
                    : new VisionOut("error", j.To, camera, DepartureId: j.DepartureId, Message: "bộ đệm clip không có đoạn nào trong khoảng lượt rời"));
            }
            catch (IOException e)
            {
                Emit(new VisionOut("error", j.To, camera, DepartureId: j.DepartureId, Message: e.Message));
            }
        }
    }

    private static void Apply(VisionPipeline pipe, ActivityGate gate, ConcurrentQueue<VisionIn> inbox, DateTimeOffset now, double t, OsnetEmbedder? reid)
    {
        while (inbox.TryDequeue(out var m))
        {
            switch (m.Type)
            {
                case "state":
                    pipe.Parking.Armed = m.Armed ?? pipe.Parking.Armed;
                    pipe.Parking.StaffMode = m.StaffMode ?? pipe.Parking.StaffMode;
                    pipe.Parking.DoorCameraHealthy = m.DoorCameraHealthy ?? pipe.Parking.DoorCameraHealthy;
                    if (m.NextTicketNo is { } no && pipe.Parking.Tickets.Open.Count == 0)
                    {
                        pipe.Parking.Tickets.ResumeNumbering(no, now);
                    }

                    break;
                case "door_exit" when m.DoorCameraId is { } cam:
                    pipe.Parking.DoorExits.AddExternal(cam, m.Ts ?? now, m.Source ?? "nvr");
                    break;
                case "wake":
                    gate.Wake(t, m.Seconds);
                    break;
                case "staff":
                    pipe.SetStaffGallery(StaffGallery(m.Staff ?? [], reid));
                    break;
                case "stop":
                    throw new OperationCanceledException();
            }
        }
    }

    private static VisionStats Stats(long frames, double fpsIn, List<double> ms, string detector, string? reid)
    {
        var s = ms.Order().ToList();
        double P(double q) => s.Count == 0 ? 0 : Math.Round(s[(int)Math.Min(s.Count - 1, Math.Round(q * (s.Count - 1)))], 1);
        return new VisionStats(frames, Math.Round(fpsIn, 2), P(0.5), P(0.95), detector, reid);
    }

    private static readonly Lock StdoutLock = new();

    private static void Emit(VisionOut m)
    {
        lock (StdoutLock)
        {
            Console.Out.WriteLine(VisionIpc.Write(m));
            Console.Out.Flush();
        }
    }

    private static DateTimeOffset Now() => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ShopSchedule.VietnamTime);

    /// <summary>Job giữ sống tới khi tiến trình thoát: đóng handle cuối của job sẽ giết mọi tiến trình trong đó (KILL_ON_JOB_CLOSE).</summary>
    private static Native.CpuLimit? _cpuLimit;

    /// <summary>docs/tech/07 mục 7.3: vào Job Object giới hạn <paramref name="percent"/>% tổng CPU (0 = không giới hạn). ffmpeg con vào theo.</summary>
    private static void LimitCpu(int percent)
    {
        if (percent is <= 0 or >= 100)
        {
            return;
        }

        try
        {
            _cpuLimit = Native.CpuLimit.Create(percent);
            _cpuLimit?.Assign(Process.GetCurrentProcess());
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Console.Error.WriteLine($"apg-vision: không đặt được giới hạn CPU {percent}%: {e.Message}");
        }
    }

    /// <summary>docs/tech/07 mục 7.3: apg-vision chạy ưu tiên BelowNormal để không làm chậm phần mềm bán hàng.</summary>
    private static void LowerPriority()
    {
        try
        {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException or InvalidOperationException)
        {
            Console.Error.WriteLine($"apg-vision: không hạ được ưu tiên: {e.Message}");
        }
    }
}
