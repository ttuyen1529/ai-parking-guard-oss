using Apg.Core.Alerts;
using Apg.Edge.Api;
using Apg.Edge.Db;
using Apg.Edge.Media;

namespace Apg.Edge.Engine;

/// <summary>Chuyển cảnh báo trong engine/DB sang <see cref="AlertDto"/> của hợp đồng 06.</summary>
public sealed class AlertMapper(DeviceStore devices, EventStore events, AuthStore auth, MediaService media, TicketStore tickets)
{
    public AlertDto Map(Alert a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var row = events.Alert(a.Id);
        return Build(a, row?.AcknowledgedBy, row?.Note);
    }

    public AlertDto Map(EventStore.AlertRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Build(row.ToCore(), row.AcknowledgedBy, row.Note);
    }

    private AlertDto Build(Alert a, string? acknowledgedBy, string? note)
    {
        var cam = a.CameraId is null ? null : devices.Camera(a.CameraId);
        if (a is { SourceType: AlertSourceType.Departure, SourceId: { } depId } && tickets.DepartureInfo(depId) is { } d)
        {
            // Thẻ lượt rời (TUY-124): ảnh người đến + xe lúc mở phiếu, người đang dắt xe, toàn cảnh lúc ra, clip, lý do và điểm.
            var depMedia = media.RefsFor("departure", depId);
            var tickMedia = media.RefsFor("ticket", d.TicketId);
            var depSnaps = depMedia.Where(m => m.Kind is "snapshot").ToList();
            return new AlertDto(
                a.Id, a.Level, a.Code, a.Title, a.Status, a.Shadow, a.CreatedAt, a.UpdatedAt, d.FirstOut,
                cam is null ? null : new CameraRef(cam.Id, cam.Name),
                new SourceRef(EnumText.Snake(a.SourceType), a.SourceId),
                d.TicketId,
                new AlertImages(depSnaps.Count == 0 ? null : depSnaps)
                {
                    ArrivalPerson = tickMedia.FirstOrDefault(m => m.Kind is "crop_person"),
                    ArrivalVehicle = tickMedia.FirstOrDefault(m => m.Kind is "crop_vehicle"),
                    Taker = depMedia.FirstOrDefault(m => m.Kind is "crop_person"),
                },
                // Giao diện tra lời theo reason.{rule}.{code}, nên bỏ tiền tố "R1." của mã trong score_breakdown.
                depMedia.FirstOrDefault(m => m.Kind is "clip"),
                [.. d.Reasons.Select(r => r with { Code = r.Code.StartsWith(r.Rule + ".", StringComparison.Ordinal) ? r.Code[(r.Rule.Length + 1)..] : r.Code })],
                d.Score,
                Person(acknowledgedBy), Person(a.ResolvedBy),
                a.Resolution, note);
        }

        var snaps = a.SourceType == AlertSourceType.Incident && a.SourceId is not null
            ? media.RefsFor("incident", a.SourceId)
            : [];
        return new AlertDto(
            a.Id, a.Level, a.Code, a.Title, a.Status, a.Shadow, a.CreatedAt, a.UpdatedAt, null,
            cam is null ? null : new CameraRef(cam.Id, cam.Name),
            new SourceRef(EnumText.Snake(a.SourceType), a.SourceId),
            null,
            new AlertImages(snaps.Count == 0 ? null : snaps),
            null, [], null,
            Person(acknowledgedBy), Person(a.ResolvedBy),
            a.Resolution, note);
    }

    /// <summary>Người thao tác lưu dạng client id; hiện tên nhân viên nếu thiết bị gắn với nhân viên.</summary>
    private PersonRef? Person(string? clientId)
    {
        if (clientId is null)
        {
            return null;
        }

        var c = auth.Clients().FirstOrDefault(x => string.Equals(x.Id, clientId, StringComparison.Ordinal));
        if (c is null)
        {
            return new PersonRef(clientId, clientId);
        }

        return new PersonRef(c.StaffId ?? c.Id, auth.StaffName(c.StaffId) ?? c.Name);
    }
}
