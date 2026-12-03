using System.Globalization;
using System.Text;
using System.Text.Json;
using Apg.Core.Events;

namespace Apg.Connectors.Dahua;

/// <summary>
/// Chuyển một phần của <c>/cgi-bin/eventManager.cgi?action=attach</c> thành <see cref="NvrEvent"/>.
/// Dạng văn bản: <c>Code=CrossLineDetection;action=Start;index=0;data={...}</c>; heartbeat là chữ <c>Heartbeat</c>.
/// <c>index</c> là kênh 0-based, ta cộng 1. Dahua có Start/Stop rõ ràng nên không cần gộp.
/// <para>Tên trường theo tài liệu HTTP API công khai; phải kiểm lại trên fixture thật (TUY-100).</para>
/// </summary>
public static class DahuaEventParser
{
    public static NvrEvent? Parse(string deviceId, ReadOnlySpan<byte> body, DateTimeOffset received)
    {
        var text = Encoding.UTF8.GetString(body).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text.StartsWith("Heartbeat", StringComparison.OrdinalIgnoreCase))
        {
            return new NvrEvent(deviceId, 0, NvrEventKind.Heartbeat, EventState.Pulse, EventTarget.Unknown,
                null, null, null, received, Raw(text));
        }

        var fields = SplitFields(text, out var dataJson);
        if (!fields.TryGetValue("Code", out var code))
        {
            return null;
        }

        using var data = dataJson is null ? null : TryParseJson(dataJson);
        var d = data?.RootElement;

        var kind = MapKind(code, Str(d, "Action"));
        if (kind is null)
        {
            return null;
        }

        var state = fields.GetValueOrDefault("action")?.ToUpperInvariant() switch
        {
            "START" => EventState.Start,
            "STOP" => EventState.Stop,
            _ => EventState.Pulse,
        };

        var channel = int.TryParse(fields.GetValueOrDefault("index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)
            ? idx + 1
            : 0;

        var target = code switch
        {
            "SmartMotionHuman" => EventTarget.Human,
            "SmartMotionVehicle" => EventTarget.Vehicle,
            _ => MapObjectType(d is { } dd && dd.ValueKind == JsonValueKind.Object && dd.TryGetProperty("Object", out var o) ? Str(o, "ObjectType") : null),
        };

        DateTimeOffset? tsDevice = null;
        if (d is { } de && de.ValueKind == JsonValueKind.Object && de.TryGetProperty("UTC", out var utc) && utc.TryGetInt64(out var secs))
        {
            tsDevice = DateTimeOffset.FromUnixTimeSeconds(secs);
        }

        return new NvrEvent(
            deviceId,
            channel,
            kind.Value,
            state,
            target,
            Str(d, "RuleID") ?? Str(d, "RuleId") ?? Str(d, "Name"),
            kind == NvrEventKind.LineCross ? MapDirection(Str(d, "Direction")) : null,
            tsDevice,
            received,
            Raw(text));
    }

    internal static NvrEventKind? MapKind(string code, string? action) => code switch
    {
        "VideoMotion" or "SmartMotionHuman" or "SmartMotionVehicle" => NvrEventKind.Motion,
        "CrossLineDetection" => NvrEventKind.LineCross,
        "CrossRegionDetection" => action?.ToUpperInvariant() switch
        {
            "ENTER" or "APPEAR" => NvrEventKind.RegionEnter,
            "LEAVE" or "DISAPPEAR" => NvrEventKind.RegionExit,
            _ => NvrEventKind.Intrusion,
        },
        "VideoLoss" => NvrEventKind.VideoLoss,
        "VideoBlind" => NvrEventKind.Tamper,
        "AlarmLocal" => NvrEventKind.IoAlarm,
        _ => null,
    };

    internal static EventTarget MapObjectType(string? t) => t?.ToUpperInvariant() switch
    {
        "HUMAN" => EventTarget.Human,
        "VEHICLE" or "MOTOR" or "NONMOTOR" => EventTarget.Vehicle,
        _ => EventTarget.Unknown,
    };

    internal static LineDirection MapDirection(string? d) => d?.ToUpperInvariant() switch
    {
        "LEFTTORIGHT" => LineDirection.AToB,
        "RIGHTTOLEFT" => LineDirection.BToA,
        _ => LineDirection.Both,
    };

    /// <summary>Tách "k=v;k=v;data={...}". Phần data là JSON và có thể chứa ';' nên lấy hết phần còn lại.</summary>
    internal static Dictionary<string, string> SplitFields(string text, out string? dataJson)
    {
        dataJson = null;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dataAt = text.IndexOf("data=", StringComparison.OrdinalIgnoreCase);
        var head = dataAt >= 0 ? text[..dataAt] : text;
        if (dataAt >= 0)
        {
            dataJson = text[(dataAt + "data=".Length)..].Trim();
        }

        foreach (var pair in head.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                result[pair[..eq]] = pair[(eq + 1)..];
            }
        }

        return result;
    }

    private static JsonDocument? TryParseJson(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()
            : null;

    private static JsonElement Raw(string text) =>
        JsonSerializer.SerializeToElement(new RawBody("text", text), RawBodyContext.Default.RawBody);
}
