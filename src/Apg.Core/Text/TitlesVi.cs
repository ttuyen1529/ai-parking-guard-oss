using System.Globalization;
using Apg.Core.Events;

namespace Apg.Core.Text;

/// <summary>Tiêu đề tiếng Việt sinh sẵn cho tray/Telegram (API vẫn trả mã + tham số để giao diện tự dịch).</summary>
public static class TitlesVi
{
    public static string R0Intrusion(EventTarget target, string cameraName, DateTimeOffset localTime)
    {
        var what = target switch
        {
            EventTarget.Human => "Có người vào khu để xe",
            EventTarget.Vehicle => "Có xe vào khu để xe",
            _ => "Có chuyển động ở khu để xe",
        };
        return $"{what} lúc {localTime.ToString("HH:mm", CultureInfo.InvariantCulture)} ({cameraName})";
    }
}
