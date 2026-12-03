using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Apg.Core.Alerts;
using Apg.Edge.Auth;
using Apg.Edge.Db;
using Apg.Edge.Devices;
using Apg.Edge.Engine;
using Apg.Edge.Json;
using Apg.Edge.Media;
using Apg.Edge.Realtime;
using Microsoft.AspNetCore.Mvc;
using static Apg.Edge.Auth.ApiAuth;

namespace Apg.Edge.Api;

/// <summary>REST + WebSocket MVP-0 theo docs/tech/06 mục 6.5–6.6.</summary>
public static class Endpoints
{
    private static readonly Role[] OwnerStaff = [Role.Owner, Role.Staff];
    private static readonly Role[] OwnerInstaller = [Role.Owner, Role.Installer];
    private static readonly Role[] Everyone = [Role.Owner, Role.Staff, Role.Installer, Role.Tray];
    /// <summary>Ảnh ngoại hình nhân viên tự hết hạn sau một ca dài nhất (TUY-123).</summary>
    private static readonly TimeSpan StaffPhotoTtl = TimeSpan.FromHours(16);
    private static readonly string[] OwnerPerms = ["counter", "owner", "settings", "devices"];
    private static readonly string[] StaffPerms = ["counter"];
    private static readonly string[] InstallerPerms = ["devices", "commissioning"];
    private static readonly string[] TrayPerms = ["stream", "ack"];
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.UtcNow;

    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var api = app.MapGroup("/api/v1").Idempotent();
        MapAuth(api);
        MapStaff(api);
        MapSite(api);
        MapDevices(api);
        MapZonesAndDiscovery(api);
        MapCommissioning(api);
        MapTickets(api);
        MapReview(api);
        MapAlerts(api);
        MapSettings(api);
        MapStream(api);
        OnboardingEndpoints.Map(api);
    }

    private static void MapAuth(RouteGroupBuilder api)
    {
        api.MapPost("/auth/bootstrap", (HttpContext ctx, AuthStore auth, SiteStore site, GuardEngine engine, [FromBody] BootstrapRequest? body) =>
        {
            if (!IsLocal(ctx))
            {
                return Error(403, "bootstrap_local_only", "Chỉ khởi tạo được trên chính máy trông xe (127.0.0.1).");
            }

            site.EnsureSite();
            var r = auth.Bootstrap(body?.OwnerName ?? "Chủ quán", body?.DeviceName ?? "Máy quầy");
            if (r is null)
            {
                return Error(409, "already_bootstrapped", "Đã có chủ quán.");
            }

            if (!string.IsNullOrWhiteSpace(body?.SiteName))
            {
                site.Patch(new SitePatch(body.SiteName, null, null, null, null));
                engine.Invalidate();
            }

            return Results.Json(r, ApiJson.Options);
        }).Produces<PairResult>();

        // OB-4 (docs/tech/10 mục 10.3, màn 0): trang /setup và apg-tray hỏi máy đã có chủ quán chưa, có đang mở từ chính máy quầy không.
        // Không cần token: chỉ lộ hai cờ, không có dữ liệu quán.
        api.MapGet("/setup/status", async (HttpContext ctx, AuthStore auth, Health.INetworkProfiles net, CancellationToken ct) =>
        {
            if (!IsLocal(ctx))
            {
                return Results.Json(new SetupStatusDto(auth.HasOwner(), false), ApiJson.Options);
            }

            var profiles = await SafeProfilesAsync(net, ct).ConfigureAwait(false);
            return Results.Json(new SetupStatusDto(auth.HasOwner(), true, profiles, profiles.Any(p => p.BlocksPhones)), ApiJson.Options);
        })
            .Produces<SetupStatusDto>();

        // OB-5: chủ quán bấm "Cho phép điện thoại kết nối" trên máy quầy → đổi mạng Công cộng sang Riêng tư (dịch vụ chạy LocalSystem).
        api.MapPost("/setup/network/private", async (HttpContext ctx, AuthStore auth, Health.INetworkProfiles net, CancellationToken ct) =>
        {
            if (!IsLocal(ctx))
            {
                return Error(403, "local_only", "Chỉ đổi được trên chính máy trông xe.");
            }

            try
            {
                await net.MakePrivateAsync(ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException e)
            {
                return Error(500, "network_change_failed", "Không đổi được loại mạng: " + e.Message);
            }

            var profiles = await SafeProfilesAsync(net, ct).ConfigureAwait(false);
            return Results.Json(new SetupStatusDto(auth.HasOwner(), true, profiles, profiles.Any(p => p.BlocksPhones)), ApiJson.Options);
        })
            .Produces<SetupStatusDto>().Audit("network_private", null).Roles(Role.Owner);

        // apg-tray chạy trên chính máy quán lấy token vai trò tray (chỉ nghe stream và ack). Chỉ nhận từ 127.0.0.1.
        api.MapPost("/auth/local-tray", (HttpContext ctx, AuthStore auth) =>
            IsLocal(ctx)
                ? Results.Json(auth.IssueLocalTray("Khay " + Environment.MachineName), ApiJson.Options)
                : Error(403, "local_only", "Chỉ ứng dụng khay trên chính máy trông xe được gọi."))
            .Produces<PairResult>();

        api.MapPost("/auth/pairing-codes", (HttpContext ctx, AuthStore auth, PairingCodeRequest body) =>
                Results.Json(auth.CreatePairingCode(body.Role, body.Kind, ctx.Caller()!.ClientId, $"{ctx.Request.Scheme}://{ctx.Request.Host}"), ApiJson.Options))
            .Produces<PairingCodeDto>()
            .Roles(OwnerInstaller);

        api.MapPost("/auth/pair", (AuthStore auth, PairRequest body) =>
                auth.Pair(body.Code, body.DeviceName, body.Kind) is { } r
                    ? Results.Json(r, ApiJson.Options)
                    : Error(400, "pair_code_invalid", "Mã ghép sai hoặc đã hết hạn."))
            .Produces<PairResult>()
            .Audit("pair_device", null)
            .RequireRateLimiting("pair");

        api.MapGet("/auth/me", (HttpContext ctx, AuthStore auth) =>
        {
            var c = ctx.Caller()!;
            var perms = c.Role switch
            {
                Role.Owner => OwnerPerms,
                Role.Staff => StaffPerms,
                Role.Installer => InstallerPerms,
                _ => TrayPerms,
            };
            return Results.Json(new MeDto(c.Role, auth.StaffName(c.StaffId) ?? c.Name, c.ClientId, c.StaffId, perms), ApiJson.Options);
        })
            .Produces<MeDto>().Roles(Everyone);

        api.MapGet("/clients", (AuthStore auth) => Results.Json(auth.Clients(), ApiJson.Options))
            .Produces<IReadOnlyList<ClientDeviceDto>>().Roles(Role.Owner);
        api.MapDelete("/clients/{id}", (AuthStore auth, string id) =>
            auth.Revoke(id) ? Results.NoContent() : Error(404, "client_not_found", "Không có thiết bị này.")).Audit("revoke_device", "id")
            .Roles(Role.Owner);
    }

    private static void MapStaff(RouteGroupBuilder api)
    {
        api.MapGet("/staff", (AuthStore auth) => Results.Json(auth.Staff(), ApiJson.Options))
            .Produces<IReadOnlyList<StaffDto>>().Roles(Role.Owner);
        api.MapPost("/staff", (AuthStore auth, StaffCreate body) =>
            body.Role is "owner" or "staff" or "installer"
                ? Results.Json(auth.AddStaff(body.DisplayName, body.Role), ApiJson.Options, statusCode: 201)
                : Error(400, "invalid_role", "role phải là owner, staff hoặc installer."))
            .Produces<StaffDto>().Audit("add_staff", null)
            .Roles(Role.Owner);
        // TUY-123: ảnh ngoại hình nhân viên **theo ca** (tối đa 5), để apg-vision nhận ra nhân viên dắt xe khi đang trong ca.
        // Nguyên tắc riêng tư (docs/tech/07 mục 7.6, ui-ux nguyên tắc 7): không giữ ảnh lâu dài. Ảnh tự xóa khi hết ca
        // (PATCH on_shift=false) và hết hạn tối đa sau 16 giờ nếu quên tắt ca.
        api.MapGet("/staff/{id}/appearance", (AuthStore auth, MediaService media, string id) =>
            auth.Staff().Any(s => string.Equals(s.Id, id, StringComparison.Ordinal))
                ? Results.Json(media.RefsFor("staff", id).Where(m => m.Kind is "ref_image").ToList(), ApiJson.Options)
                : Error(404, "staff_not_found", "Không có nhân viên này."))
            .Produces<IReadOnlyList<MediaRef>>().Roles(Role.Owner);
        api.MapPost("/staff/{id}/appearance", (AuthStore auth, MediaService media, TimeProvider time, string id, StaffAppearanceIn body) =>
        {
            if (!auth.Staff().Any(s => string.Equals(s.Id, id, StringComparison.Ordinal)))
            {
                return Error(404, "staff_not_found", "Không có nhân viên này.");
            }

            byte[] img;
            try
            {
                img = Convert.FromBase64String(body.ImageBase64);
            }
            catch (FormatException)
            {
                return Error(400, "invalid_image", "image_base64 không phải base64.");
            }

            if (img.Length is < 100 or > 2_000_000 || img[0] != 0xFF || img[1] != 0xD8)
            {
                return Error(400, "invalid_image", "Cần ảnh JPEG dưới 2 MB.");
            }

            if (media.RefsFor("staff", id).Count(m => m.Kind is "ref_image") >= 5)
            {
                return Error(409, "too_many_photos", "Tối đa 5 ảnh mỗi nhân viên; xóa bớt trước.");
            }

            var mid = media.Save("ref_image", "staff", id, img, "image/jpeg", time.GetUtcNow() + StaffPhotoTtl);
            return Results.Json(media.RefsFor("staff", id).Single(m => string.Equals(m.Id, mid, StringComparison.Ordinal)), ApiJson.Options, statusCode: 201);
        })
            .Produces<MediaRef>().Audit("add_staff_appearance", "id").Roles(Role.Owner);
        api.MapDelete("/staff/{id}/appearance", (MediaService media, string id) =>
        {
            media.DeleteAll("staff", id);
            return Results.NoContent();
        })
            .Audit("delete_staff_appearance", "id").Roles(Role.Owner);
        api.MapPatch("/staff/{id}", (AuthStore auth, MediaService media, string id, StaffPatch body) =>
        {
            if (body.OnShift is false || body.Active is false)
            {
                media.DeleteAll("staff", id); // hết ca hoặc nghỉ việc: xóa ảnh ngoại hình
            }

            return auth.PatchStaff(id, body) is { } s ? Results.Json(s, ApiJson.Options) : Error(404, "staff_not_found", "Không có nhân viên này.");
        })
            .Produces<StaffDto>().Audit("update_staff", "id")
            .Roles(Role.Owner);
    }

    private static void MapSite(RouteGroupBuilder api)
    {
        api.MapGet("/site", (GuardEngine engine) => Results.Json(engine.SiteDto(), ApiJson.Options))
            .Produces<SiteDto>().Roles(Role.Owner, Role.Staff, Role.Installer);
        api.MapPatch("/site", (GuardEngine engine, SiteStore site, OnboardingStore onboarding, SitePatch body) =>
        {
            site.Patch(body);
            if (body.AlertMode is AlertMode.Shadow)
            {
                onboarding.RecordOnce("finish", "start_shadow"); // OB-11: mốc "cài xong, bắt đầu chạy thử"
            }

            engine.Invalidate();
            return Results.Json(engine.SiteDto(), ApiJson.Options);
        })
            .Produces<SiteDto>().Audit("change_setting", null)
            .Roles(Role.Owner);

        api.MapPost("/site/pause", (GuardEngine engine, SiteStore site, TimeProvider time, MinutesBody body) =>
            SiteChange(engine, () => site.SetPause(time.GetUtcNow().AddMinutes(Math.Clamp(body.Minutes, 1, 24 * 60)))))
            .Produces<SiteDto>().Audit("pause", null)
            .Roles(Role.Owner);
        api.MapDelete("/site/pause", (GuardEngine engine, SiteStore site) => SiteChange(engine, () => site.SetPause(null)))
            .Produces<SiteDto>().Audit("unpause", null)
            .Roles(Role.Owner);
        api.MapPost("/site/unattended", (GuardEngine engine, SiteStore site, TimeProvider time, MinutesBody body) =>
            SiteChange(engine, () => site.SetUnattended(time.GetUtcNow().AddMinutes(Math.Clamp(body.Minutes, 1, 12 * 60)))))
            .Produces<SiteDto>().Audit("unattended_on", null)
            .Roles(OwnerStaff);
        api.MapDelete("/site/unattended", (GuardEngine engine, SiteStore site) => SiteChange(engine, () => site.SetUnattended(null)))
            .Produces<SiteDto>().Audit("unattended_off", null)
            .Roles(OwnerStaff);

        api.MapPost("/site/staff-mode", (HttpContext ctx, GuardEngine engine, SiteStore site, MinutesBody body) =>
        {
            var r = site.StartStaffMode(ctx.Caller()!.ClientId, body.Minutes);
            engine.Invalidate();
            return Results.Json(r, ApiJson.Options);
        })
            .Produces<StaffModeDto>().Audit("staff_mode_on", null)
            .Roles(OwnerStaff);
        api.MapDelete("/site/staff-mode", (GuardEngine engine, SiteStore site) =>
        {
            var r = site.StopStaffMode();
            engine.Invalidate();
            return Results.Json(r, ApiJson.Options);
        })
            .Produces<StaffModeDto>().Audit("staff_mode_off", null)
            .Roles(OwnerStaff);

        api.MapGet("/schedule", (SiteStore site) => Results.Json(site.GetScheduleDto(), ApiJson.Options))
            .Produces<ScheduleDto>().Roles(Role.Owner);
        api.MapPut("/schedule", (GuardEngine engine, SiteStore site, ScheduleDto body) =>
        {
            try
            {
                var r = site.PutSchedule(body);
                engine.Invalidate();
                return Results.Json(r, ApiJson.Options);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException)
            {
                return Error(400, "schedule_invalid", ex.Message);
            }
        })
            .Produces<ScheduleDto>().Audit("change_schedule", null)
            .Roles(Role.Owner);

        api.MapGet("/counter/snapshot", async (GuardEngine engine, SiteStore site, TicketStore tickets, StreamHub hub, TimeProvider time) =>
        {
            var seq = hub.Seq; // lấy trước để client không bỏ sót tin phát trong lúc dựng snapshot
            var alerts = await engine.OpenAlertsAsync().ConfigureAwait(false);
            return Results.Json(new CounterSnapshot(engine.SiteDto(), [.. tickets.OpenTickets()], [.. engine.SlotViews()], alerts, engine.SystemStatus, site.GetStaffMode(), time.GetUtcNow(), seq), ApiJson.Options);
        })
            .Produces<CounterSnapshot>().Roles(OwnerStaff);

        api.MapGet("/health", (GuardEngine engine, EdgeOptions opt, TimeProvider time, Health.SystemMetrics metrics) =>
        {
            var comps = engine.SystemStatus;
            var status = comps.Any(c => c.Status == ComponentStatus.Down) ? ComponentStatus.Down
                : comps.Count > 0 ? ComponentStatus.Degraded : ComponentStatus.Ok;
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(opt.DataDir))!);
            return Results.Json(new HealthDto(status, comps, metrics.CpuPercent(), Health.SystemMetrics.RamPercent(),
                Math.Round(drive.AvailableFreeSpace / 1073741824.0, 1), (long)(time.GetUtcNow() - StartedAt).TotalSeconds,
                typeof(Endpoints).Assembly.GetName().Version?.ToString() ?? "0"), ApiJson.Options);
        })
            .Produces<HealthDto>().Roles(Role.Owner, Role.Staff, Role.Installer);
    }

    private static void MapDevices(RouteGroupBuilder api)
    {
        api.MapPost("/devices", async (DeviceStore store, DeviceSupervisor sup, GuardEngine engine, DeviceCreate body, CancellationToken ct) =>
        {
            var vendor = body.Vendor?.ToLowerInvariant();
            if (vendor is not (null or "hikvision" or "dahua" or "onvif"))
            {
                return Error(400, "vendor_unsupported", "Hỗ trợ hikvision, dahua và onvif (camera hãng khác, thường chỉ có motion).");
            }

            ProbeResult probe;
            try
            {
                probe = await DeviceProbe.ProbeAsync(new Uri($"http://{body.Host}:{body.HttpPort ?? 80}"), vendor, body.Username, body.Password, ct).ConfigureAwait(false);
            }
            catch (ProbeException ex)
            {
                // Không dùng 401 ở đây: web hiểu 401 là token của chính nó bị thu hồi.
                return Error(422, ex.Code, ex.Message);
            }

            var dev = store.Add(probe.Vendor, body.Host, body.HttpPort, body.Username, body.Password, probe.Model, probe.Firmware, probe.Serial,
                body.Channels ?? probe.Channels, probe.ChannelNames);
            sup.Reload();
            engine.Invalidate();
            return Results.Json(DeviceDto(store, engine, dev), ApiJson.Options, statusCode: 201);
        })
            .Produces<DeviceDto>().Audit("add_device", null)
            .Roles(OwnerInstaller);

        api.MapGet("/devices", (DeviceStore store, GuardEngine engine) =>
            Results.Json(store.Devices().Select(d => DeviceDto(store, engine, d)).ToList(), ApiJson.Options))
            .Produces<IReadOnlyList<DeviceDto>>().Roles(OwnerInstaller);
        api.MapGet("/devices/{id}", (DeviceStore store, GuardEngine engine, string id) =>
            store.Device(id) is { } d ? Results.Json(DeviceDto(store, engine, d), ApiJson.Options) : Error(404, "device_not_found", "Không có thiết bị này."))
            .Produces<DeviceDto>().Roles(OwnerInstaller);
        api.MapDelete("/devices/{id}", (DeviceStore store, DeviceSupervisor sup, GuardEngine engine, string id) =>
        {
            if (!store.DeleteDevice(id))
            {
                return Error(404, "device_not_found", "Không có thiết bị này.");
            }

            sup.Reload();
            engine.Invalidate();
            return Results.NoContent();
        }).Audit("delete_device", "id")
            .Roles(OwnerInstaller);

        api.MapPost("/devices/{id}/event-test", async (DeviceStore store, GuardEngine engine, string id, [FromBody] EventTestRequest? body, CancellationToken ct) =>
        {
            if (store.Device(id) is null)
            {
                return Error(404, "device_not_found", "Không có thiết bị này.");
            }

            var seconds = Math.Clamp(body?.Seconds ?? 60, 5, 120);
            var events = await engine.ListenAsync(id, TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false);
            var cams = store.Cameras().Where(c => string.Equals(c.DeviceId, id, StringComparison.Ordinal)).ToDictionary(c => c.Channel);
            var items = events.Where(e => e.Kind != Core.Events.NvrEventKind.Heartbeat).Select(e =>
            {
                cams.TryGetValue(e.Channel, out var cam);
                return new EventTestItem(e.TsReceived, e.Channel, cam?.Id, cam?.Name, EnumText.Snake(e.Kind), EnumText.Snake(e.State),
                    EnumText.Snake(e.Target), e.RuleId, e.Direction is { } d ? EnumText.Snake(d) : null);
            }).ToList();
            var smart = items.Any(i => i.Kind is "intrusion" or "line_cross" or "region_enter" || !string.Equals(i.Target, "unknown", StringComparison.Ordinal));
            var verdict = smart ? "smart" : items.Count > 0 ? "motion_only" : "none";
            return Results.Json(new EventTestResult(seconds, events.Count(e => e.Kind == Core.Events.NvrEventKind.Heartbeat), verdict, items), ApiJson.Options);
        })
            .Produces<EventTestResult>().Roles(OwnerInstaller);

        api.MapGet("/cameras", (DeviceStore store, GuardEngine engine) =>
            Results.Json(store.Cameras().Select(c => CameraDto(engine, c)).ToList(), ApiJson.Options))
            .Produces<IReadOnlyList<CameraDto>>().Roles(Role.Owner, Role.Staff, Role.Installer);
        api.MapPatch("/cameras/{id}", (DeviceStore store, GuardEngine engine, OnboardingStore onboarding, string id, CameraPatch body) =>
        {
            if (body.StreamUrl is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "rtsp" or "rtsps" && u.UserInfo.Length > 0)
            {
                return Error(400, "stream_url_has_credentials", "Không ghi mật khẩu vào URL; apg-edge tự dùng tài khoản của đầu ghi.");
            }

            var before = store.Camera(id);
            var c = store.Patch(id, body);
            engine.Invalidate();
            if (before is { RoleSource: "guess" or "default" } && body.Role is { } role)
            {
                // OB-11: người cài giữ nguyên hay sửa vai trò đã đoán.
                onboarding.Record("cameras", before.RoleEnum == role ? "role_confirmed" : "role_changed", before.RoleSource);
            }

            return c is null ? Error(404, "camera_not_found", "Không có camera này.") : Results.Json(CameraDto(engine, c), ApiJson.Options);
        })
            .Produces<CameraDto>().Audit("change_camera", "id")
            .Roles(OwnerInstaller);

        api.MapPost("/cameras/{id}/snapshot", async (DeviceStore store, SnapshotFetcher fetcher, MediaService media, string id, CancellationToken ct) =>
        {
            if (store.Camera(id) is not { } cam || store.Device(cam.DeviceId) is not { } dev)
            {
                return Error(404, "camera_not_found", "Không có camera này.");
            }

            byte[]? jpeg;
            try
            {
                jpeg = await fetcher.FetchAsync(dev, cam.Channel, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                jpeg = null;
            }

            if (jpeg is null)
            {
                return Error(502, "snapshot_failed", "Đầu ghi không trả ảnh.");
            }

            var mid = media.Save("snapshot", "camera", cam.Id, jpeg, "image/jpeg");
            return Results.Json(media.RefsFor("camera", cam.Id).Single(m => string.Equals(m.Id, mid, StringComparison.Ordinal)), ApiJson.Options);
        })
            .Produces<MediaRef>().Roles(Role.Owner, Role.Staff, Role.Installer);
    }

    private static void MapZonesAndDiscovery(RouteGroupBuilder api)
    {
        api.MapGet("/cameras/{id}/zones", (DeviceStore devices, ZoneStore zones, string id) =>
            devices.Camera(id) is null ? Error(404, "camera_not_found", "Không có camera này.") : Results.Json(zones.ForCamera(id), ApiJson.Options))
            .Produces<IReadOnlyList<ZoneDto>>()
            .Roles(Role.Owner, Role.Staff, Role.Installer);

        api.MapPut("/cameras/{id}/zones", (DeviceStore devices, ZoneStore zones, CalibrationStore cal, GuardEngine engine, string id, ZonesPut body) =>
        {
            if (devices.Camera(id) is null)
            {
                return Error(404, "camera_not_found", "Không có camera này.");
            }

            var problems = Core.Geometry.ZoneRules.Validate([.. body.Zones.Select(ZoneStore.ToInput)]);
            if (problems.Count > 0)
            {
                return Error(400, "zones_invalid", problems[0].Message, new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["problems"] = problems.Select(p => new { index = p.Index, code = p.Code, message = p.Message }).ToList(),
                });
            }

            zones.Replace(id, body.Zones);
            cal.UpdateGroundPoints(id);
            var saved = zones.ForCamera(id);
            engine.Invalidate();
            return Results.Json(saved, ApiJson.Options);
        })
            .Produces<IReadOnlyList<ZoneDto>>().Audit("change_zones", "id")
            .Roles(OwnerInstaller);

        api.MapPost("/cameras/{id}/calibration", (DeviceStore devices, CalibrationStore cal, GuardEngine engine, string id, CalibrationIn body) =>
        {
            if (devices.Camera(id) is null)
            {
                return Error(404, "camera_not_found", "Không có camera này.");
            }

            try
            {
                var r = cal.Save(id, body);
                engine.Invalidate();
                return Results.Json(r, ApiJson.Options);
            }
            catch (ArgumentException ex)
            {
                return Error(400, "calibration_invalid", ex.Message);
            }
        }).Produces<CalibrationDto>().Audit("calibrate_camera", "id").Roles(OwnerInstaller);

        api.MapGet("/cameras/{id}/calibration", (CalibrationStore cal, string id) =>
            cal.Get(id) is { } r ? Results.Json(r, ApiJson.Options) : Error(404, "calibration_not_found", "Camera này chưa hiệu chỉnh."))
            .Produces<CalibrationDto>().Roles(OwnerInstaller);

        api.MapDelete("/cameras/{id}/calibration", (CalibrationStore cal, GuardEngine engine, string id) =>
        {
            if (!cal.Delete(id))
            {
                return Error(404, "calibration_not_found", "Camera này chưa hiệu chỉnh.");
            }

            engine.Invalidate();
            return Results.NoContent();
        }).Audit("delete_calibration", "id").Roles(OwnerInstaller);

        // Đọc vùng/vạch đã cài trên đầu ghi, trả về dạng ZoneIn để giao diện gộp vào bản vẽ (không tự lưu).
        api.MapPost("/cameras/{id}/zones/sync-nvr", async (DeviceStore devices, string id, CancellationToken ct) =>
        {
            if (devices.Camera(id) is not { } cam || devices.Device(cam.DeviceId) is not { } dev)
            {
                return Error(404, "camera_not_found", "Không có camera này.");
            }

            if (!string.Equals(dev.Vendor, "hikvision", StringComparison.Ordinal))
            {
                return Error(422, "vendor_unsupported", "Mới đọc được vùng từ đầu ghi Hikvision (Dahua làm sau).");
            }

            using var http = Apg.Connectors.Streaming.NvrHttpClient.Create(dev.BaseUri, dev.Username, devices.Password(dev));
            http.Timeout = TimeSpan.FromSeconds(8);
            var zones = new List<ZoneIn>();
            var ch = cam.Channel.ToString(CultureInfo.InvariantCulture);
            try
            {
                foreach (var (path, line) in new[] { ($"/ISAPI/Smart/FieldDetection/{ch}", false), ($"/ISAPI/Smart/LineDetection/{ch}", true) })
                {
                    using var r = await http.GetAsync(new Uri(path, UriKind.Relative), ct).ConfigureAwait(false);
                    if (!r.IsSuccessStatusCode)
                    {
                        continue;
                    }

                    var xml = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var regions = line ? Apg.Connectors.Hikvision.HikvisionRegionReader.ParseLine(xml) : Apg.Connectors.Hikvision.HikvisionRegionReader.ParseField(xml);
                    zones.AddRange(regions.Select(g => new ZoneIn(null, line ? "exit_line" : "parking_area",
                        (line ? "Vạch đầu ghi " : "Vùng đầu ghi ") + g.RuleId,
                        [.. (line ? g.Points.Take(2) : g.Points).Select(p => new[] { Math.Round(p.X, 3), Math.Round(p.Y, 3) })],
                        null, g.RuleId, null)));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return Error(422, "device_unreachable", "Không đọc được cấu hình vùng từ đầu ghi.");
            }

            return Results.Json(new ZoneSyncResult(zones, "hikvision"), ApiJson.Options);
        })
            .Produces<ZoneSyncResult>().Roles(OwnerInstaller);

        api.MapPost("/discovery/scans", (DiscoveryService discovery, [FromBody] DiscoveryRequest? body) =>
            Results.Json(discovery.Start(body ?? new DiscoveryRequest(null, null)), ApiJson.Options, statusCode: 202))
            .Produces<DiscoveryJobDto>().Roles(OwnerInstaller);
        api.MapGet("/discovery/scans/{id}", (DiscoveryService discovery, string id) =>
            discovery.Get(id) is { } j ? Results.Json(j, ApiJson.Options) : Error(404, "scan_not_found", "Không có lượt dò này (giữ 1 giờ)."))
            .Produces<DiscoveryJobDto>().Roles(OwnerInstaller);
    }

    private static void MapTickets(RouteGroupBuilder api)
    {
        api.MapGet("/tickets", (TicketStore t, string? state, DateTimeOffset? from, DateTimeOffset? to) =>
            Results.Json(new Page<TicketDto>(t.Tickets(state, from, to), null), ApiJson.Options))
            .Produces<Page<TicketDto>>().Roles(OwnerStaff);

        api.MapGet("/tickets/{id}", (TicketStore t, MediaService media, string id) =>
            t.Ticket(id) is { } r
                ? Results.Json(r.Departure is { } d ? r with { Departure = d with { Clip = ClipOf(media, d.Id) } } : r, ApiJson.Options)
                : Error(404, "ticket_not_found", "Không có phiếu xe này."))
            .Produces<TicketDetailDto>().Roles(OwnerStaff);

        // Ô đỗ đã vẽ. Trạng thái thật do apg-vision cập nhật (MVP-1); khi chưa chạy AI thì là "unknown".
        api.MapGet("/slots", (ZoneStore zones, GuardEngine engine, string? camera_id) =>
            Results.Json(engine.SlotViews().Where(s => camera_id is null || string.Equals(s.CameraId, camera_id, StringComparison.Ordinal)).ToList(), ApiJson.Options))
            .Produces<IReadOnlyList<SlotViewDto>>().Roles(OwnerStaff);
    }

    // Shadow mode (TUY-126, docs/tech/08 mục 8.4): lấy mẫu, gán nhãn, giờ dàn dựng, báo cáo chỉ số và cổng phát hành.
    private static void MapReview(RouteGroupBuilder api)
    {
        api.MapGet("/review/queue", (ReviewStore r, MediaService media, string? status, string? day, int? limit) =>
            Results.Json(new Page<ReviewSampleDto>([.. r.Queue(!string.Equals(status, "all", StringComparison.Ordinal), day, Math.Clamp(limit ?? 100, 1, 500))
                .Select(s => s with { Clip = s.DepartureId is { } d ? ClipOf(media, d) : null })], null), ApiJson.Options))
            .Produces<Page<ReviewSampleDto>>().Roles(OwnerInstaller);

        api.MapGet("/review/samples/{id}", (ReviewStore r, MediaService media, string id) =>
            r.Sample(id) is { } s
                ? Results.Json(s with { Clip = s.DepartureId is { } d ? ClipOf(media, d) : null }, ApiJson.Options)
                : Error(404, "sample_not_found", "Không có mẫu này."))
            .Produces<ReviewSampleDto>().Roles(OwnerInstaller);

        api.MapPut("/review/samples/{id}", (HttpContext ctx, ReviewStore r, string id, ReviewLabelRequest body) =>
        {
            try
            {
                return Results.Json(r.Label(id, body.Label, ctx.Caller()!.Name, body.Notes), ApiJson.Options);
            }
            catch (KeyNotFoundException)
            {
                return Error(404, "sample_not_found", "Không có mẫu này.");
            }
            catch (ArgumentException e)
            {
                return Error(400, "invalid_label", e.Message.Split(" (Parameter")[0]);
            }
        }).Produces<ReviewSampleDto>().Audit("review_label", "id").Roles(OwnerInstaller);

        // Lấy mẫu một ngày của quán (mặc định hôm qua). GuardEngine cũng tự chạy cho các ngày đã qua.
        api.MapPost("/review/sample-day", (ReviewStore r, SiteStore site, MediaService media, TimeProvider time, [FromBody] SampleDayRequest? body) =>
        {
            var zone = site.LoadSchedule().Zone;
            if (body?.Day is { } d && !DateOnly.TryParseExact(d, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            {
                return Error(400, "invalid_day", "day dạng YYYY-MM-DD.");
            }

            var day = body?.Day is { } s ? DateOnly.ParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : ReviewStore.ShopDay(time.GetUtcNow(), zone).AddDays(-1);
            var res = r.SampleDay(day, zone);
            return Results.Json(res with { ClipsDiscarded = res.UnsampledSilent.Sum(d => media.DeleteFor("departure", d)) }, ApiJson.Options);
        }).Produces<SampleDayResult>().Roles(OwnerInstaller);

        api.MapPost("/review/staged", (HttpContext ctx, ReviewStore r, StagedWindowRequest body) =>
        {
            try
            {
                return Results.Json(r.AddStaged(body.From, body.To, body.CameraId, body.Note, ctx.Caller()!.Name), ApiJson.Options, statusCode: 201);
            }
            catch (ArgumentException e)
            {
                return Error(400, "invalid_range", e.Message.Split(" (Parameter")[0]);
            }
        }).Produces<StagedWindowDto>().Audit("review_staged", null).Roles(OwnerInstaller);

        api.MapGet("/review/staged", (ReviewStore r) => Results.Json(r.Staged(), ApiJson.Options))
            .Produces<IReadOnlyList<StagedWindowDto>>().Roles(OwnerInstaller);

        // Báo cáo chỉ số và cổng đạt/không đạt để bật live. Mặc định 14 ngày gần nhất.
        api.MapGet("/metrics/shadow", (ReviewStore r, SiteStore site, TimeProvider time, DateTimeOffset? from, DateTimeOffset? to) =>
        {
            var end = to ?? time.GetUtcNow();
            var start = from ?? end.AddDays(-14);
            var (items, ctx) = r.MetricsInput(site.Get().Name, start, end, site.LoadSchedule());
            return Results.Json(Apg.Core.Shadow.ShadowMetrics.Build(items, [ctx], time.GetUtcNow()), ApiJson.Options);
        }).Produces<Apg.Core.Shadow.ShadowReport>().Roles(OwnerInstaller);
    }

    private static void MapCommissioning(RouteGroupBuilder api)
    {
        api.MapPost("/commissioning/runs", (HttpContext ctx, Commissioning c) =>
            Results.Json(c.Start(ctx.Caller()!.ClientId), ApiJson.Options, statusCode: 201))
            .Produces<CommissioningRunDto>().Audit("commissioning_start", null).Roles(OwnerInstaller);

        api.MapGet("/commissioning/runs/latest", (Commissioning c) =>
            c.Latest() is { } r ? Results.Json(r, ApiJson.Options) : Error(404, "run_not_found", "Chưa có phiên nghiệm thu."))
            .Produces<CommissioningRunDto>().Roles(OwnerInstaller);

        api.MapGet("/commissioning/runs/{id}", (Commissioning c, string id) =>
            c.Get(id) is { } r ? Results.Json(r, ApiJson.Options) : Error(404, "run_not_found", "Không có phiên nghiệm thu này."))
            .Produces<CommissioningRunDto>().Roles(OwnerInstaller);

        // {action: start, kind: exit|unplug, camera_id, exit_zone_id?, lighting: day|ir} hoặc {action: stop, walk_id}
        api.MapPost("/commissioning/runs/{id}/walks", (Commissioning c, string id, WalkRequest body) =>
        {
            if (c.Get(id) is not { FinishedAt: null })
            {
                return Error(404, "run_not_found", "Không có phiên nghiệm thu đang mở.");
            }

            try
            {
                if (string.Equals(body.Action, "start", StringComparison.Ordinal))
                {
                    return Results.Json(c.StartWalk(id, body), ApiJson.Options, statusCode: 201);
                }

                return c.StopWalk(id, body.WalkId ?? "") is { } w
                    ? Results.Json(w, ApiJson.Options)
                    : Error(404, "walk_not_found", "Không có lượt thử này.");
            }
            catch (ArgumentException ex)
            {
                return Error(400, "walk_invalid", ex.Message);
            }
        }).Produces<WalkDto>().Roles(OwnerInstaller);

        api.MapPost("/commissioning/runs/{id}/finish", (Commissioning c, string id, CommissioningFinish body) =>
        {
            try
            {
                return Results.Json(c.Finish(id, body), ApiJson.Options);
            }
            catch (KeyNotFoundException)
            {
                return Error(404, "run_not_found", "Không có phiên nghiệm thu này.");
            }
            catch (ArgumentException ex)
            {
                return Error(400, "mode_invalid", ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Error(409, "mode_above_suggestion", ex.Message);
            }
        }).Produces<CommissioningRunDto>().Audit("commissioning_finish").Roles(OwnerInstaller);

        api.MapGet("/audit-log", (AuditStore audit, DateTimeOffset? from, DateTimeOffset? to, int? limit) =>
            Results.Json(audit.List(from, to, Math.Clamp(limit ?? 200, 1, 1000)), ApiJson.Options))
            .Produces<IReadOnlyList<AuditEntryDto>>().Roles(Role.Owner);

        api.MapPost("/data/erase", (MediaService media, EraseRequest body) =>
        {
            if (body.To <= body.From)
            {
                return Error(400, "invalid_range", "to phải sau from.");
            }

            var (n, bytes) = media.Erase(body.From, body.To, body.CameraId);
            return Results.Json(new EraseResult(n, bytes), ApiJson.Options);
        }).Produces<EraseResult>().Audit("erase_data", null).Roles(Role.Owner);
    }

    private static void MapAlerts(RouteGroupBuilder api)
    {
        api.MapGet("/alerts", (EventStore events, AlertMapper mapper, string? status, string? level, DateTimeOffset? from, DateTimeOffset? to,
            string? camera_id, bool? shadow, string? cursor, int? limit) =>
        {
            var (items, next) = events.Alerts(new EventStore.AlertQuery(status, level, from, to, camera_id, shadow, cursor, Math.Clamp(limit ?? 50, 1, 200)));
            return Results.Json(new Page<AlertDto>([.. items.Select(mapper.Map)], next), ApiJson.Options);
        })
            .Produces<Page<AlertDto>>().Roles(OwnerStaff);

        api.MapGet("/alerts/{id}", (EventStore events, AlertMapper mapper, string id) =>
            events.Alert(id) is { } a ? Results.Json(mapper.Map(a), ApiJson.Options) : Error(404, "alert_not_found", "Không có cảnh báo này."))
            .Produces<AlertDto>().Roles(OwnerStaff);

        api.MapPost("/alerts/{id}/ack", async (HttpContext ctx, GuardEngine engine, string id) =>
            await engine.AcknowledgeAsync(id, ctx.Caller()!.ClientId).ConfigureAwait(false) is { } a
                ? Results.Json(a, ApiJson.Options)
                : Error(404, "alert_not_found", "Không có cảnh báo này."))
            .Produces<AlertDto>().Roles(Role.Owner, Role.Staff, Role.Tray);

        api.MapPost("/alerts/{id}/resolve", async (HttpContext ctx, GuardEngine engine, string id, ResolveBody body) =>
            await engine.ResolveAsync(id, body.Resolution, body.Note, ctx.Caller()!.ClientId).ConfigureAwait(false) is { } a
                ? Results.Json(a, ApiJson.Options)
                : Error(404, "alert_not_found", "Không có cảnh báo này."))
            .Produces<AlertDto>().Roles(OwnerStaff);

        api.MapPost("/alerts/{id}/seen", (HttpContext ctx, EventStore events, string id, SeenBody body) =>
        {
            if (events.Alert(id) is null)
            {
                return Error(404, "alert_not_found", "Không có cảnh báo này.");
            }

            events.Seen(id, ctx.Caller()!.ClientId, body.ShownAt);
            return Results.NoContent();
        }).Roles(OwnerStaff);

        api.MapGet("/incidents", (EventStore events, DateTimeOffset? from, DateTimeOffset? to, int? limit) =>
            Results.Json(events.Incidents(from, to, Math.Clamp(limit ?? 100, 1, 500)), ApiJson.Options))
            .Produces<IReadOnlyList<IncidentDto>>().Roles(OwnerStaff);
        api.MapGet("/incidents/{id}", (EventStore events, string id) =>
            events.Incident(id) is { } i ? Results.Json(i, ApiJson.Options) : Error(404, "incident_not_found", "Không có sự cố này."))
            .Produces<IncidentDto>().Roles(OwnerStaff);

        api.MapGet("/media/{id}", (MediaService media, string id, long exp, string? sig) =>
            media.Read(id, exp, sig) is { } m ? Results.File(m.Data, m.Mime) : Error(403, "media_link_invalid", "Liên kết ảnh sai hoặc đã hết hạn."));

        api.MapGet("/metrics/daily", (EventStore events, string from, string to) =>
        {
            if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
                || !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) || t < f || t.DayNumber - f.DayNumber > 92)
            {
                return Error(400, "invalid_range", "from/to dạng YYYY-MM-DD, tối đa 92 ngày.");
            }

            return Results.Json(events.Daily(f, t, Core.Schedule.ShopSchedule.VietnamTime), ApiJson.Options);
        })
            .Produces<IReadOnlyList<DailyMetrics>>().Roles(OwnerInstaller);
    }

    private static void MapSettings(RouteGroupBuilder api)
    {
        var defaultsAlerts = new AlertSettings(new TelegramSettings("off", []), NoticeAfterHours: true, TrayVolumeMin: 70);
        api.MapGet("/settings/alerts", (SiteStore site) => Results.Json(site.GetSetting("alerts", defaultsAlerts), ApiJson.Options))
            .Produces<AlertSettings>().Roles(Role.Owner);
        api.MapPatch("/settings/alerts", (SiteStore site, AlertSettingsPatch p) =>
        {
            var cur = site.GetSetting("alerts", defaultsAlerts);
            // Telegram đang chờ quyết định (docs/tech/05 mục 5.1): lưu cấu hình nhưng chưa có kênh nào gửi đi.
            var next = new AlertSettings(p.Telegram ?? cur.Telegram, p.NoticeAfterHours ?? cur.NoticeAfterHours,
                Math.Clamp(p.TrayVolumeMin ?? cur.TrayVolumeMin, 0, 100));
            site.SetSetting("alerts", next);
            return Results.Json(next, ApiJson.Options);
        })
            .Produces<AlertSettings>().Audit("change_setting", null)
            .Roles(Role.Owner);
        api.MapPost("/settings/alerts/test", async (GuardEngine engine) =>
        {
            await engine.TestAlertAsync().ConfigureAwait(false);
            return Results.NoContent();
        }).Roles(OwnerInstaller);

        api.MapGet("/settings/privacy", (SiteStore site) =>
            Results.Json(new PrivacySettings(site.Get().RetentionHours, site.GetSetting("privacy.blur_faces", false)), ApiJson.Options))
            .Produces<PrivacySettings>().Roles(Role.Owner);
        api.MapPatch("/settings/privacy", (GuardEngine engine, SiteStore site, PrivacyPatch p) =>
        {
            if (p.RetentionHours is { } h)
            {
                site.Patch(new SitePatch(null, null, null, h, null));
                engine.Invalidate();
            }

            if (p.BlurFacesInCrops is { } b)
            {
                site.SetSetting("privacy.blur_faces", b);
            }

            return Results.Json(new PrivacySettings(site.Get().RetentionHours, site.GetSetting("privacy.blur_faces", false)), ApiJson.Options);
        })
            .Produces<PrivacySettings>().Audit("change_setting", null)
            .Roles(Role.Owner);
    }

    private static void MapStream(RouteGroupBuilder api)
    {
        api.Map("/stream", async (HttpContext ctx, StreamHub hub, TimeProvider time) =>
        {
            var caller = ctx.Caller();
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                return Error(400, "websocket_required", "Cần kết nối WebSocket.");
            }

            if (caller is null)
            {
                return Error(401, "unauthorized", "Token sai hoặc đã bị thu hồi.");
            }

            long? since = long.TryParse(ctx.Request.Query["since_seq"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : null;
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            var (sub, replay) = hub.Subscribe(caller.Role, since);
            using (sub)
            {
                var ct = ctx.RequestAborted;
                await Send(ws, hub.Envelope(hub.Seq, "hello", new { server_time = time.GetUtcNow(), stream_seq = hub.Seq, role = caller.Role }), ct).ConfigureAwait(false);
                if (replay is null)
                {
                    await Send(ws, hub.Envelope(hub.Seq, "resync", new { }), ct).ConfigureAwait(false);
                }
                else
                {
                    foreach (var m in replay)
                    {
                        await Send(ws, m, ct).ConfigureAwait(false);
                    }
                }

                var sender = Task.Run(async () =>
                {
                    await foreach (var m in sub.Channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                    {
                        await Send(ws, m, ct).ConfigureAwait(false);
                    }
                }, ct);

                var buf = new byte[4096];
                try
                {
                    while (ws.State == WebSocketState.Open)
                    {
                        var r = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close)
                        {
                            break;
                        }

                        if (Encoding.UTF8.GetString(buf, 0, r.Count).Contains("\"ping\"", StringComparison.Ordinal))
                        {
                            await sub.Channel.Writer.WriteAsync(hub.Envelope(hub.Seq, "pong", new { }), ct).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
                {
                    // client mất kết nối
                }

                sub.Channel.Writer.TryComplete();
                try
                {
                    await sender.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
                {
                    // đã đóng
                }

                if (ws.State == WebSocketState.Open)
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).ConfigureAwait(false);
                }
            }

            return Results.Empty;
        });
    }

    private static Task Send(WebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);

    private static IResult SiteChange(GuardEngine engine, Action change)
    {
        change();
        engine.Invalidate();
        return Results.Json(engine.SiteDto(), ApiJson.Options);
    }

    /// <summary>Clip của lượt rời (URL ký 15 phút), nếu apg-vision đã cắt và chưa hết hạn.</summary>
    private static async Task<IReadOnlyList<Health.NetProfile>> SafeProfilesAsync(Health.INetworkProfiles net, CancellationToken ct)
    {
        try
        {
            return await net.ListAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private static MediaRef? ClipOf(MediaService media, string departureId) =>
        media.RefsFor("departure", departureId).FirstOrDefault(m => string.Equals(m.Kind, "clip", StringComparison.Ordinal));

    private static CameraDto CameraDto(GuardEngine engine, DeviceStore.CameraRow c) =>
        new(c.Id, c.DeviceId, c.Channel, c.Name, c.RoleEnum, c.Enabled, c.AiEnabled, engine.IsArmed(c), c.PolicyEnum, c.Status, null, engine.IsCalibrated(c.Id), c.StreamUrl, c.RoleSource);

    private static DeviceDto DeviceDto(DeviceStore store, GuardEngine engine, DeviceStore.DeviceRow d) =>
        new(d.Id, d.Kind, d.Vendor, d.Host, d.HttpPort, d.Username, d.Model, d.Firmware, d.Serial, d.Status, d.LastSeenAt,
            [.. store.Cameras().Where(c => string.Equals(c.DeviceId, d.Id, StringComparison.Ordinal)).Select(c => CameraDto(engine, c))]);
}
