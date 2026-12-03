using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Apg.Core;
using Apg.Edge.Api;
using Apg.Edge.Db;
using Apg.Platform;

namespace Apg.Edge.Media;

/// <summary>
/// Lưu ảnh/clip mã hóa AES-GCM ở <c>media/YYYYMMDD/*.bin</c>, cấp URL ký HMAC hết hạn sau 15 phút (06 mục 6.1),
/// và dọn theo hạn lưu.
/// </summary>
public sealed class MediaService
{
    private static readonly TimeSpan UrlLifetime = TimeSpan.FromMinutes(15);

    private readonly EventStore _events;
    private readonly SiteStore _site;
    private readonly TimeProvider _time;
    private readonly string _root;
    private readonly byte[] _encKey;
    private readonly byte[] _signKey;

    public MediaService(EventStore events, SiteStore site, PortablePlatform platform, EdgeOptions options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(options);
        _events = events;
        _site = site;
        _time = time;
        _root = options.MediaDir;
        _encKey = platform.DeriveKey("apg/media/v1");
        _signKey = platform.DeriveKey("apg/media-url/v1");
    }

    public string Save(string kind, string ownerType, string ownerId, ReadOnlySpan<byte> data, string mime) =>
        Save(kind, ownerType, ownerId, data, mime, null);

    /// <summary>Lưu media mã hóa. <paramref name="expires"/> null: hết hạn theo <c>retention_hours</c> của quán.</summary>
    public string Save(string kind, string ownerType, string ownerId, ReadOnlySpan<byte> data, string mime, DateTimeOffset? expires)
    {
        var now = _time.GetUtcNow();
        var id = Ids.New("med", _time);
        var rel = Path.Combine(now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), id + ".bin");
        var full = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, PortablePlatform.Seal(_encKey, data));
        _events.AddMedia(id, kind, ownerType, ownerId, rel, mime, data.Length, expires ?? now.AddHours(_site.Get().RetentionHours));
        return id;
    }

    public MediaRef Ref(EventStore.MediaRow m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var exp = _time.GetUtcNow().Add(UrlLifetime);
        var expUnix = exp.ToUnixTimeSeconds();
        return new MediaRef(m.Id, m.Kind, $"/api/v1/media/{m.Id}?exp={expUnix}&sig={Sign(m.Id, expUnix)}", m.Mime, exp);
    }

    public IReadOnlyList<MediaRef> RefsFor(string ownerType, string ownerId) =>
        [.. _events.MediaFor(ownerType, ownerId).Select(Ref)];

    /// <summary>Giải mã nếu chữ ký và hạn hợp lệ.</summary>
    public (byte[] Data, string Mime)? Read(string id, long exp, string? sig)
    {
        if (sig is null || exp < _time.GetUtcNow().ToUnixTimeSeconds()
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(sig), Encoding.ASCII.GetBytes(Sign(id, exp))))
        {
            return null;
        }

        var m = _events.Media(id);
        if (m is null)
        {
            return null;
        }

        var full = Path.Combine(_root, m.Path);
        return File.Exists(full) ? (PortablePlatform.Open(_encKey, File.ReadAllBytes(full)), m.Mime) : null;
    }

    /// <summary>Xóa file trước rồi xóa dòng (06 mục 6.3).</summary>
    /// <summary>Giải mã một media (dùng nội bộ, vd gửi ảnh ngoại hình nhân viên cho apg-vision). Null nếu không có.</summary>
    public byte[]? Open(string id)
    {
        if (_events.Media(id) is not { } m || !File.Exists(Path.Combine(_root, m.Path)))
        {
            return null;
        }

        return PortablePlatform.Open(_encKey, File.ReadAllBytes(Path.Combine(_root, m.Path)));
    }

    public IReadOnlyList<EventStore.MediaRow> RowsFor(string ownerType, string ownerId) => _events.MediaFor(ownerType, ownerId);

    public int DeleteAll(string ownerType, string ownerId) => Delete([.. _events.MediaFor(ownerType, ownerId)]).Count;

    public int Cleanup() => Delete(_events.ExpiredMedia(_time.GetUtcNow())).Count;

    /// <summary>Thời gian giữ tối đa của media đã ghim (cảnh báo được xác nhận là trộm/đáng ngờ), docs/tech/06 mục 6.3.</summary>
    public static readonly TimeSpan PinFor = TimeSpan.FromDays(30);

    /// <summary>Ghim media của <paramref name="ownerType"/>/<paramref name="ownerId"/> 30 ngày. Trả số media đã ghim.</summary>
    public int Pin(string ownerType, string ownerId) => _events.PinMedia(ownerType, ownerId, _time.GetUtcNow() + PinFor);

    /// <summary>Xóa ngay media của một chủ sở hữu (vd clip của lượt rời silent không được lấy mẫu). Media đã ghim thì giữ.</summary>
    public int DeleteFor(string ownerType, string ownerId)
    {
        var now = _time.GetUtcNow();
        return Delete([.. _events.MediaFor(ownerType, ownerId).Where(m => !_events.IsPinned(m.Id, now))]).Count;
    }

    /// <summary>Xóa theo yêu cầu của chủ thể dữ liệu (POST /data/erase). Trả về số file và số byte đã xóa.</summary>
    public (int Count, long Bytes) Erase(DateTimeOffset from, DateTimeOffset to, string? cameraId)
    {
        var rows = _events.MediaInRange(from, to, cameraId);
        Delete(rows);
        return (rows.Count, rows.Sum(r => r.Bytes));
    }

    private List<EventStore.MediaRow> Delete(IReadOnlyList<EventStore.MediaRow> rows)
    {
        var done = new List<EventStore.MediaRow>();
        foreach (var m in rows)
        {
            var full = Path.Combine(_root, m.Path);
            if (File.Exists(full))
            {
                File.Delete(full);
            }

            _events.DeleteMedia(m.Id);
            done.Add(m);
        }

        return done;
    }

    private string Sign(string id, long exp)
    {
        var mac = HMACSHA256.HashData(_signKey, Encoding.UTF8.GetBytes($"{id}:{exp.ToString(CultureInfo.InvariantCulture)}"));
        return Convert.ToBase64String(mac.AsSpan(0, 16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
