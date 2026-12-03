using Apg.Connectors.Streaming;
using Apg.Edge.Db;

namespace Apg.Edge.Devices;

/// <summary>Lấy ảnh JPEG qua API đầu ghi (R0: ngay lúc nhận sự kiện và sau 2 s).</summary>
public sealed class SnapshotFetcher(DeviceStore devices)
{
    public async Task<byte[]?> FetchAsync(DeviceStore.DeviceRow dev, int channel, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dev);
        using var http = NvrHttpClient.Create(dev.BaseUri, dev.Username, devices.Password(dev));
        http.Timeout = TimeSpan.FromSeconds(5);
        var uri = new Uri(Snapshots.Path(dev.Vendor, channel), UriKind.Relative);
        if (dev.Vendor is "onvif")
        {
            // ONVIF: hỏi GetSnapshotUri của profile thứ <channel> (TUY-109).
            var soap = new Apg.Connectors.Onvif.OnvifSoap(http, dev.Username, devices.Password(dev));
            var profiles = await soap.GetProfilesAsync(ct).ConfigureAwait(false);
            if (profiles.Count < channel)
            {
                return null;
            }

            uri = await soap.GetSnapshotUriAsync(profiles[channel - 1].Token, ct).ConfigureAwait(false);
        }

        using var resp = await http.GetAsync(uri, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? bytes : null;
    }
}
