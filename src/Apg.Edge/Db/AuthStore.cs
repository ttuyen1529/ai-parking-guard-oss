using System.Security.Cryptography;
using System.Text;
using Apg.Core;
using Apg.Edge.Api;
using Dapper;

namespace Apg.Edge.Db;

/// <summary>staff, client_device, pairing_code, idempotency (06 mục 6.2). DB chỉ lưu hash SHA-256 của token.</summary>
public sealed class AuthStore(Database db, TimeProvider time)
{
    public sealed record Caller(string ClientId, Role Role, string? StaffId, string Name);

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public bool HasOwner()
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM staff WHERE role = 'owner'") > 0;
    }

    /// <summary>Tạo chủ quán đầu tiên và token cho thiết bị đang cài. Trả null nếu đã có chủ quán.</summary>
    public PairResult? Bootstrap(string ownerName, string deviceName)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM staff WHERE role = 'owner'", transaction: tx) > 0)
        {
            return null;
        }

        var now = Database.Iso(time.GetUtcNow());
        var staffId = Ids.New("stf", time);
        c.Execute("INSERT INTO staff (id, display_name, role, created_at) VALUES (@staffId, @ownerName, 'owner', @now)",
            new { staffId, ownerName, now }, tx);
        var result = InsertClient(c, tx, staffId, deviceName, ClientKind.Browser, Role.Owner);
        tx.Commit();
        return result;
    }

    /// <summary>Token vai trò tray cho apg-tray trên chính máy này. Thu hồi token tray cũ cùng tên để không tích lũy.</summary>
    public PairResult IssueLocalTray(string deviceName)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        c.Execute("UPDATE client_device SET revoked_at = @now WHERE kind = 'tray' AND name = @deviceName AND revoked_at IS NULL",
            new { now = Database.Iso(time.GetUtcNow()), deviceName }, tx);
        var r = InsertClient(c, tx, null, deviceName, ClientKind.Tray, Role.Tray);
        tx.Commit();
        return r;
    }

    public PairingCodeDto CreatePairingCode(Role role, ClientKind kind, string createdBy, string baseUrl)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var expires = time.GetUtcNow().AddMinutes(10);
        using var c = db.Open();
        c.Execute("DELETE FROM pairing_code WHERE expires_at < @now OR code = @code", new { now = Database.Iso(time.GetUtcNow()), code });
        c.Execute("INSERT INTO pairing_code (code, role, kind, created_by, expires_at) VALUES (@code, @role, @kind, @createdBy, @exp)",
            new { code, role = SiteStore.Snake<Role>(role), kind = SiteStore.Snake<ClientKind>(kind), createdBy, exp = Database.Iso(expires) });
        return new PairingCodeDto(code, $"{baseUrl.TrimEnd('/')}/#/pair?code={code}", expires);
    }

    /// <summary>Đổi mã ghép lấy token. Mã dùng một lần, hết hạn sau 10 phút.</summary>
    public PairResult? Pair(string code, string deviceName, ClientKind kind)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var now = time.GetUtcNow();
        var row = c.QuerySingleOrDefault<(string Role, string ExpiresAt)?>(
            "SELECT role, expires_at FROM pairing_code WHERE code = @code AND used_at IS NULL", new { code }, tx);
        if (row is not { } r || DateTimeOffset.Parse(r.ExpiresAt, System.Globalization.CultureInfo.InvariantCulture) < now)
        {
            return null;
        }

        c.Execute("UPDATE pairing_code SET used_at = @now WHERE code = @code", new { now = Database.Iso(now), code }, tx);
        var role = Enum.Parse<Role>(r.Role, ignoreCase: true);
        var result = InsertClient(c, tx, null, deviceName, kind, role);
        tx.Commit();
        return result;
    }

    public Caller? Authenticate(string token)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(string Id, string Role, string? StaffId, string Name)?>(
            "SELECT id, role, staff_id, name FROM client_device WHERE token_hash = @h AND revoked_at IS NULL", new { h = Hash(token) });
        if (row is not { } r)
        {
            return null;
        }

        c.Execute("UPDATE client_device SET last_seen_at = @now WHERE id = @id", new { now = Database.Iso(time.GetUtcNow()), id = r.Id });
        return new Caller(r.Id, Enum.Parse<Role>(r.Role, ignoreCase: true), r.StaffId, r.Name);
    }

    public IReadOnlyList<ClientDeviceDto> Clients()
    {
        using var c = db.Open();
        return [.. c.Query<ClientRow>("SELECT * FROM client_device ORDER BY created_at").Select(ToDto)];
    }

    public bool Revoke(string id)
    {
        using var c = db.Open();
        return c.Execute("UPDATE client_device SET revoked_at = @now WHERE id = @id AND revoked_at IS NULL",
            new { now = Database.Iso(time.GetUtcNow()), id }) > 0;
    }

    public IReadOnlyList<StaffDto> Staff()
    {
        using var c = db.Open();
        return [.. c.Query<(string Id, string DisplayName, string Role, long Active, string CreatedAt, long OnShift, long Photos)>(
                """
                SELECT s.id, s.display_name, s.role, s.active, s.created_at, s.on_shift,
                  (SELECT COUNT(*) FROM media m WHERE m.owner_type = 'staff' AND m.owner_id = s.id AND m.kind = 'ref_image') AS photos
                FROM staff s ORDER BY s.created_at
                """)
            .Select(r => new StaffDto(r.Id, r.DisplayName, r.Role, r.Active != 0, DateTimeOffset.Parse(r.CreatedAt, System.Globalization.CultureInfo.InvariantCulture),
                r.OnShift != 0, (int)r.Photos))];
    }

    public StaffDto AddStaff(string name, string role)
    {
        var id = Ids.New("stf", time);
        using var c = db.Open();
        c.Execute("INSERT INTO staff (id, display_name, role, created_at) VALUES (@id, @name, @role, @now)",
            new { id, name, role, now = Database.Iso(time.GetUtcNow()) });
        return Staff().Single(s => string.Equals(s.Id, id, StringComparison.Ordinal));
    }

    public StaffDto? PatchStaff(string id, StaffPatch p)
    {
        ArgumentNullException.ThrowIfNull(p);
        using var c = db.Open();
        c.Execute("UPDATE staff SET display_name = COALESCE(@DisplayName, display_name), active = COALESCE(@Active, active), on_shift = COALESCE(@OnShift, on_shift) WHERE id = @id",
            new { p.DisplayName, p.Active, p.OnShift, id });
        return Staff().SingleOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
    }

    public string? StaffName(string? staffId)
    {
        if (staffId is null)
        {
            return null;
        }

        using var c = db.Open();
        return c.QuerySingleOrDefault<string>("SELECT display_name FROM staff WHERE id = @staffId", new { staffId });
    }

    /// <summary>Kết quả đã lưu cho (client, Idempotency-Key) trong 24 giờ, nếu có.</summary>
    public (int Status, string? Body)? GetIdempotent(string clientId, string key)
    {
        using var c = db.Open();
        return c.QuerySingleOrDefault<(int, string?)?>(
            "SELECT status, body FROM idempotency WHERE client_id = @clientId AND key = @key AND created_at > @since",
            new { clientId, key, since = Database.Iso(time.GetUtcNow().AddHours(-24)) });
    }

    public void SaveIdempotent(string clientId, string key, int status, string? body)
    {
        using var c = db.Open();
        c.Execute(
            "INSERT OR REPLACE INTO idempotency (client_id, key, status, body, created_at) VALUES (@clientId, @key, @status, @body, @now)",
            new { clientId, key, status, body, now = Database.Iso(time.GetUtcNow()) });
        c.Execute("DELETE FROM idempotency WHERE created_at < @since", new { since = Database.Iso(time.GetUtcNow().AddHours(-24)) });
    }

    private PairResult InsertClient(Microsoft.Data.Sqlite.SqliteConnection c, System.Data.IDbTransaction tx, string? staffId, string name, ClientKind kind, Role role)
    {
        var token = NewToken();
        var id = Ids.New("cli", time);
        var now = time.GetUtcNow();
        c.Execute(
            "INSERT INTO client_device (id, staff_id, name, kind, role, token_hash, created_at) VALUES (@id, @staffId, @name, @kind, @role, @hash, @now)",
            new { id, staffId, name, kind = SiteStore.Snake<ClientKind>(kind), role = SiteStore.Snake<Role>(role), hash = Hash(token), now = Database.Iso(now) },
            tx);
        return new PairResult(token, new ClientDeviceDto(id, staffId, name, kind, role, now, null, null));
    }

    private sealed class ClientRow
    {
        public string Id { get; set; } = "";
        public string? StaffId { get; set; }
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Role { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? LastSeenAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
    }

    private static ClientDeviceDto ToDto(ClientRow r) => new(
        r.Id, r.StaffId, r.Name, Enum.Parse<ClientKind>(r.Kind, true), Enum.Parse<Role>(r.Role, true), r.CreatedAt, r.LastSeenAt, r.RevokedAt);
}
