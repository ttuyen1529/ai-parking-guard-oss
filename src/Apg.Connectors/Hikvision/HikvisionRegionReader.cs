using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Apg.Connectors.Hikvision;

/// <summary>Một vùng/vạch đã cài trên đầu ghi, toạ độ chuẩn hóa 0..1, gốc trên-trái như <c>zone.points_img</c>.</summary>
public sealed record NvrRegion(string Kind, string RuleId, IReadOnlyList<(double X, double Y)> Points, string? Direction);

/// <summary>
/// Đọc vùng xâm nhập (<c>/ISAPI/Smart/FieldDetection/{ch}</c>) và vạch (<c>/ISAPI/Smart/LineDetection/{ch}</c>)
/// để ánh xạ <c>nvr_rule_id</c> (06 mục 6.5 sync-nvr). ISAPI dùng lưới <c>normalizedScreenSize</c> (thường 1000×1000)
/// với gốc ở <b>dưới-trái</b>, nên Y được lật lại. Chỉ lấy vùng/vạch đang có toạ độ.
/// <para>Theo tài liệu ISAPI công khai; chưa kiểm trên thiết bị thật (TUY-100).</para>
/// </summary>
public static class HikvisionRegionReader
{
    private static readonly XmlReaderSettings XmlSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    public static IReadOnlyList<NvrRegion> ParseField(string xml) => Parse(xml, "FieldDetectionRegion", "RegionCoordinates", "intrusion");

    public static IReadOnlyList<NvrRegion> ParseLine(string xml) => Parse(xml, "LineItem", "Coordinates", "line");

    private static List<NvrRegion> Parse(string xml, string itemName, string coordName, string kind)
    {
        XDocument doc;
        try
        {
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, XmlSettings);
            doc = XDocument.Load(xr);
        }
        catch (XmlException)
        {
            return [];
        }

        var size = doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, "normalizedScreenSize", StringComparison.Ordinal));
        var w = Num(Child(size, "normalizedScreenWidth")) ?? 1000;
        var h = Num(Child(size, "normalizedScreenHeight")) ?? 1000;

        var result = new List<NvrRegion>();
        foreach (var item in doc.Descendants().Where(e => string.Equals(e.Name.LocalName, itemName, StringComparison.Ordinal)))
        {
            var id = Child(item, "id")?.Value.Trim();
            var enabled = Child(item, "enabled")?.Value.Trim();
            var pts = item.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, coordName, StringComparison.Ordinal))
                .Select(c => (X: Num(Child(c, "positionX")), Y: Num(Child(c, "positionY"))))
                .Where(p => p.X is not null && p.Y is not null)
                .Select(p => (Math.Clamp(p.X!.Value / w, 0, 1), Math.Clamp(1 - (p.Y!.Value / h), 0, 1)))
                .ToList();
            if (id is null || pts.Count < 2 || string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Vùng chưa vẽ trên đầu ghi thường có toàn điểm 0.
            if (pts.All(p => p.Item1 == 0 && p.Item2 == 1))
            {
                continue;
            }

            result.Add(new NvrRegion(kind, id, pts, Child(item, "directionSensitivity")?.Value.Trim()));
        }

        return result;
    }

    private static XElement? Child(XElement? e, string name) =>
        e?.Elements().FirstOrDefault(x => string.Equals(x.Name.LocalName, name, StringComparison.Ordinal));

    private static double? Num(XElement? e) =>
        e is not null && double.TryParse(e.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
}
