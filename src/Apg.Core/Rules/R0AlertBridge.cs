using Apg.Core.Alerts;
using Apg.Core.Text;

namespace Apg.Core.Rules;

/// <summary>Chuyển thay đổi incident của R0 thành yêu cầu cảnh báo. high → alert (chuông), medium → notice ("ting").</summary>
public static class R0AlertBridge
{
    public const string Code = "r0_intrusion";

    public static AlertRequest? ToAlert(IncidentChange change, string cameraName, bool shadow, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (change is IncidentClosed || change is IncidentUpdated { Upgraded: false })
        {
            return null;
        }

        var inc = change.Incident;
        var level = inc.Severity == IncidentSeverity.High ? AlertLevel.Alert : AlertLevel.Notice;
        var title = TitlesVi.R0Intrusion(inc.Target, cameraName, TimeZoneInfo.ConvertTime(inc.OpenedAt, zone));
        return new AlertRequest(AlertSourceType.Incident, inc.Id, level, Code, title, inc.CameraId, shadow);
    }
}
