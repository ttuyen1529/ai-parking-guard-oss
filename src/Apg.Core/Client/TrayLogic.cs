using System.Text.Json;

namespace Apg.Core.Client;

public enum TraySound
{
    Notice,
    Alert,
    SystemError,
    /// <summary>Âm báo "máy trông xe đã ngừng", khác hẳn chuông cảnh báo (docs/tech/01 mục 1.6 service_down).</summary>
    ServiceDown,
}

public abstract record TrayAction;

public sealed record PlayTraySound(TraySound Sound) : TrayAction;

public sealed record ShowToast(string Title, string Text, string? AlertId) : TrayAction;

public sealed record SetTrayState(bool Connected, string Tooltip) : TrayAction;

/// <summary>
/// Bộ não của apg-tray, tách khỏi WinForms để test được (docs/tech/01 mục 1.2): đọc tin WebSocket 6.6,
/// quyết định phát âm, hiện toast, và báo động khi mất kết nối tới dịch vụ quá <see cref="DownAfter"/>.
/// </summary>
public sealed class TrayLogic(TimeProvider time)
{
    private DateTimeOffset? _lostAt;
    private DateTimeOffset? _lastDownAlarm;

    public TimeSpan DownAfter { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Nhắc lại âm báo dịch vụ chết mỗi khoảng này cho tới khi kết nối lại.</summary>
    public TimeSpan DownRepeat { get; init; } = TimeSpan.FromSeconds(30);

    public string? LatestAlertId { get; private set; }

    public bool Down { get; private set; }

    public IReadOnlyList<TrayAction> OnConnected()
    {
        var wasDown = Down;
        _lostAt = null;
        _lastDownAlarm = null;
        Down = false;
        return wasDown
            ? [new SetTrayState(true, "AI Parking Guard: đang trông"), new ShowToast("Đã kết nối lại", "Máy trông xe hoạt động trở lại.", null)]
            : [new SetTrayState(true, "AI Parking Guard: đang trông")];
    }

    public IReadOnlyList<TrayAction> OnDisconnected()
    {
        _lostAt ??= time.GetUtcNow();
        return [new SetTrayState(false, "AI Parking Guard: mất kết nối")];
    }

    /// <summary>Gọi mỗi giây.</summary>
    public IReadOnlyList<TrayAction> Tick()
    {
        if (_lostAt is not { } lost)
        {
            return [];
        }

        var now = time.GetUtcNow();
        if (now - lost < DownAfter)
        {
            return [];
        }

        if (_lastDownAlarm is { } last && now - last < DownRepeat)
        {
            return [];
        }

        var first = !Down;
        Down = true;
        _lastDownAlarm = now;
        return first
            ? [new PlayTraySound(TraySound.ServiceDown), new ShowToast("Máy trông xe đã ngừng", "Không còn nhận cảnh báo. Kiểm tra máy tính ở quầy hoặc gọi người lắp đặt.", null)]
            : [new PlayTraySound(TraySound.ServiceDown)];
    }

    /// <summary>Một tin WebSocket (phong bì <c>{seq, type, ts, data}</c>).</summary>
    public IReadOnlyList<TrayAction> OnMessage(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return [];
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var t) || !root.TryGetProperty("data", out var data))
            {
                return [];
            }

            switch (t.GetString())
            {
                case "sound.play":
                    return [new PlayTraySound(Str(data, "sound") switch
                    {
                        "notice" => TraySound.Notice,
                        "system_error" => TraySound.SystemError,
                        _ => TraySound.Alert,
                    })];
                case "alert.created" when !Bool(data, "shadow"):
                    LatestAlertId = Str(data, "id");
                    return [new ShowToast(Str(data, "title") ?? "Cảnh báo", "Bấm để mở màn quầy.", LatestAlertId)];
                case "alert.updated" when string.Equals(Str(data, "id"), LatestAlertId, StringComparison.Ordinal)
                                           && Str(data, "status") is "acknowledged" or "resolved":
                    LatestAlertId = null;
                    return [];
                default:
                    return [];
            }
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
