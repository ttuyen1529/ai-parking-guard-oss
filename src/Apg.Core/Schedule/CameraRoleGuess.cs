using System.Text;

namespace Apg.Core.Schedule;

/// <summary>
/// OB-9 (docs/tech/10 mục 10.3, màn 3): đoán vai trò camera theo tên kênh đặt trên đầu ghi ("Bai xe", "Cổng", "Quầy thu ngân").
/// So khớp không dấu, theo từ nguyên vẹn, với từ điển nhỏ tiếng Việt và tiếng Anh. Không đoán được thì trả <c>null</c>
/// (tên mặc định kiểu "Camera 01", "IPCamera 02", "D1").
/// </summary>
public static class CameraRoleGuess
{
    // Thứ tự quan trọng: cụm dài, rõ nghĩa trước ("cua ra vao" trước "cua", "cua hang" là trong quán chứ không phải cửa).
    private static readonly (string Phrase, CameraRole Role)[] Words =
    [
        ("bai xe", CameraRole.Parking), ("bai do", CameraRole.Parking), ("giu xe", CameraRole.Parking), ("de xe", CameraRole.Parking),
        ("do xe", CameraRole.Parking), ("nha xe", CameraRole.Parking), ("xe may", CameraRole.Parking), ("via he", CameraRole.Parking),
        ("san truoc", CameraRole.Parking), ("san", CameraRole.Parking), ("parking", CameraRole.Parking), ("garage", CameraRole.Parking),
        ("cua ra vao", CameraRole.Entrance), ("loi vao", CameraRole.Entrance), ("loi ra", CameraRole.Entrance), ("cong", CameraRole.Entrance),
        ("gate", CameraRole.Entrance), ("entrance", CameraRole.Entrance),
        ("cua hang", CameraRole.Indoor), ("quay", CameraRole.Indoor), ("thu ngan", CameraRole.Indoor), ("ban", CameraRole.Indoor),
        ("bep", CameraRole.Indoor), ("kho", CameraRole.Indoor), ("trong", CameraRole.Indoor), ("sanh", CameraRole.Indoor),
        ("phong", CameraRole.Indoor), ("tang", CameraRole.Indoor), ("lau", CameraRole.Indoor), ("counter", CameraRole.Indoor),
        ("cashier", CameraRole.Indoor), ("kitchen", CameraRole.Indoor), ("indoor", CameraRole.Indoor), ("room", CameraRole.Indoor),
        ("cua", CameraRole.Door), ("door", CameraRole.Door),
    ];

    public static CameraRole? FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var text = " " + Normalize(name) + " ";
        foreach (var (phrase, role) in Words)
        {
            if (text.Contains(" " + phrase + " ", StringComparison.Ordinal))
            {
                return role;
            }
        }

        return null;
    }

    private const string Marked = "àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ";
    private const string Plain = "aaaaaaaaaaaaaaaaaeeeeeeeeeeeiiiiiooooooooooooooooouuuuuuuuuuuyyyyyd";

    private static char Fold(char ch)
    {
        var lower = char.ToLowerInvariant(ch);
        var i = Marked.IndexOf(lower, StringComparison.Ordinal);
        if (i < 0)
        {
            return ch;
        }

        return char.IsUpper(ch) ? char.ToUpperInvariant(Plain[i]) : Plain[i];
    }

    /// <summary>Chữ thường không dấu, đ → d, mọi ký tự không phải chữ/số thành một khoảng trắng; tách "BaiXe" thành "bai xe".</summary>
    public static string Normalize(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var sb = new StringBuilder(s.Length + 8);
        var prevLower = false;
        // Bảng tay thay cho Normalize(FormD): ứng dụng chạy InvariantGlobalization nên không có dữ liệu Unicode để tách dấu.
        foreach (var ch in s)
        {
            if (ch is >= (char)0x0300 and <= (char)0x036F)
            {
                continue; // dấu rời (chuỗi đã tách sẵn kiểu NFD)
            }

            var c = Fold(ch);
            if (char.IsLetterOrDigit(c))
            {
                if (char.IsUpper(c) && prevLower)
                {
                    sb.Append(' ');
                }

                prevLower = char.IsLower(c);
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                prevLower = false;
                if (sb.Length > 0 && sb[^1] != ' ')
                {
                    sb.Append(' ');
                }
            }
        }

        return sb.ToString().Trim();
    }
}
