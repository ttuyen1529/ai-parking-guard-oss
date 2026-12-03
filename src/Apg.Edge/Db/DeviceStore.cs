using System.Text;
using Apg.Core;
using Apg.Core.Schedule;
using Apg.Platform;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>Bảng device và camera. Mật khẩu đầu ghi mã hóa qua <see cref="IPlatform"/>, không bao giờ trả qua API.</summary>
public sealed class DeviceStore(Database db, IPlatform platform, TimeProvider time)
{
    public sealed class DeviceRow
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "nvr";
        public string Vendor { get; set; } = "";
        public string Host { get; set; } = "";
        public int? HttpPort { get; set; }
        public string Username { get; set; } = "";
        public byte[] Secret { get; set; } = [];
        public string? Model { get; set; }
        public string? Firmware { get; set; }
        public string? Serial { get; set; }
        public string Status { get; set; } = "unknown";
        public DateTimeOffset? LastSeenAt { get; set; }

        public Uri BaseUri => new($"http://{Host}:{HttpPort ?? 80}");
    }

    public sealed class CameraRow
    {
        public string Id { get; set; } = "";
        public string DeviceId { get; set; } = "";
        public int Channel { get; set; }
        public string Name { get; set; } = "";
        public string Role { get; set; } = "other";
        public bool Enabled { get; set; } = true;
        public bool AiEnabled { get; set; }
        public string ArmedPolicy { get; set; } = "schedule";
        public string Status { get; set; } = "unknown";

        public string? StreamUrl { get; set; }

        /// <summary>OB-9: guess (đoán từ tên kênh) | default (không đoán được) | owner (người cài đã xác nhận).</summary>
        public string RoleSource { get; set; } = "owner";

        public CameraRole RoleEnum => Enum.Parse<CameraRole>(Role, ignoreCase: true);

        public ArmedPolicy PolicyEnum => Enum.Parse<ArmedPolicy>(ArmedPolicy, ignoreCase: true);
    }

    public string Password(DeviceRow d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return Encoding.UTF8.GetString(platform.UnprotectSecret(d.Secret));
    }

    public DeviceRow Add(string vendor, string host, int? httpPort, string username, string password,
        string? model, string? firmware, string? serial, int channels, IReadOnlyList<string>? channelNames = null)
    {
        var d = new DeviceRow
        {
            Id = Ids.New("dev", time), Kind = channels > 1 ? "nvr" : "camera", Vendor = vendor, Host = host, HttpPort = httpPort,
            Username = username, Secret = platform.ProtectSecret(Encoding.UTF8.GetBytes(password)),
            Model = model, Firmware = firmware, Serial = serial, Status = "online", LastSeenAt = time.GetUtcNow(),
        };
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        c.Execute(
            """
            INSERT INTO device (id, kind, vendor, host, http_port, username, secret, model, firmware, serial, status, last_seen_at, created_at)
            VALUES (@Id, @Kind, @Vendor, @Host, @HttpPort, @Username, @Secret, @Model, @Firmware, @Serial, @Status, @LastSeenAt, @Now)
            """,
            new { d.Id, d.Kind, d.Vendor, d.Host, d.HttpPort, d.Username, d.Secret, d.Model, d.Firmware, d.Serial, d.Status, LastSeenAt = Database.Iso(d.LastSeenAt), Now = Database.Iso(time.GetUtcNow()) },
            tx);
        for (var ch = 1; ch <= Math.Max(1, channels); ch++)
        {
            // OB-9: lấy tên kênh trên đầu ghi và đoán vai trò. Không đoán được thì vẫn để "bãi xe" như trước (MVP-0 chỉ giám sát
            // camera bãi xe/lối vào; để "khác" thì quán bỏ qua màn xác nhận sẽ không có cảnh báo nào).
            var name = channelNames is not null && ch <= channelNames.Count && !string.IsNullOrWhiteSpace(channelNames[ch - 1]) ? channelNames[ch - 1].Trim() : $"Camera {ch}";
            var guess = Apg.Core.Schedule.CameraRoleGuess.FromName(name);
            c.Execute(
                "INSERT INTO camera (id, device_id, channel, name, role, role_source) VALUES (@Id, @DeviceId, @ch, @Name, @Role, @Source)",
                new { Id = Ids.New("cam", time), DeviceId = d.Id, ch, Name = name, Role = SiteStore.Snake<Apg.Core.Schedule.CameraRole>(guess ?? Apg.Core.Schedule.CameraRole.Parking), Source = guess is null ? "default" : "guess" },
                tx);
        }

        tx.Commit();
        return d;
    }

    public IReadOnlyList<DeviceRow> Devices()
    {
        using var c = db.Open();
        return [.. c.Query<DeviceRow>("SELECT * FROM device ORDER BY created_at")];
    }

    public DeviceRow? Device(string id)
    {
        using var c = db.Open();
        return c.QuerySingleOrDefault<DeviceRow>("SELECT * FROM device WHERE id = @id", new { id });
    }

    public bool DeleteDevice(string id)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        c.Execute("DELETE FROM zone WHERE camera_id IN (SELECT id FROM camera WHERE device_id = @id)", new { id }, tx);
        c.Execute("DELETE FROM camera WHERE device_id = @id", new { id }, tx);
        c.Execute("DELETE FROM device_capability WHERE device_id = @id", new { id }, tx);
        var n = c.Execute("DELETE FROM device WHERE id = @id", new { id }, tx);
        tx.Commit();
        return n > 0;
    }

    public void SetDeviceStatus(string id, string status)
    {
        using var c = db.Open();
        c.Execute("UPDATE device SET status = @status, last_seen_at = CASE WHEN @status = 'online' THEN @now ELSE last_seen_at END WHERE id = @id",
            new { id, status, now = Database.Iso(time.GetUtcNow()) });
    }

    /// <summary>MVP-0 chưa đọc RTSP: trạng thái camera đi theo luồng sự kiện của đầu ghi chứa nó.</summary>
    public void SetCamerasStatus(string deviceId, string status)
    {
        using var c = db.Open();
        c.Execute("UPDATE camera SET status = @status WHERE device_id = @deviceId", new { deviceId, status });
    }

    public IReadOnlyList<CameraRow> Cameras()
    {
        using var c = db.Open();
        return [.. c.Query<CameraRow>("SELECT * FROM camera ORDER BY device_id, channel")];
    }

    public CameraRow? Camera(string id) => Cameras().SingleOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));

    public CameraRow? Patch(string id, Api.CameraPatch p)
    {
        ArgumentNullException.ThrowIfNull(p);
        using var c = db.Open();
        c.Execute(
            """
            UPDATE camera SET name = COALESCE(@Name, name), role = COALESCE(@Role, role),
              role_source = CASE WHEN @Role IS NULL THEN role_source ELSE 'owner' END, enabled = COALESCE(@Enabled, enabled),
              ai_enabled = COALESCE(@AiEnabled, ai_enabled), armed_policy = COALESCE(@ArmedPolicy, armed_policy),
              stream_url = CASE WHEN @StreamUrl IS NULL THEN stream_url WHEN @StreamUrl = '' THEN NULL ELSE @StreamUrl END
            WHERE id = @id
            """,
            new { p.Name, Role = SiteStore.Snake(p.Role), p.Enabled, p.AiEnabled, ArmedPolicy = SiteStore.Snake(p.ArmedPolicy), p.StreamUrl, id });
        return Camera(id);
    }
}
