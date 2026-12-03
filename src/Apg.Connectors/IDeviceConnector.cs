using Apg.Core.Events;

namespace Apg.Connectors;

public enum OutputKind
{
    Siren,
    Light,
    Speaker,
}

public sealed record DeviceInfo(string Vendor, string Model, string Firmware, string? Serial, int ChannelCount);

public sealed record Channel(int Number, string Name, bool Online);

/// <summary>Một connector cho mỗi đầu ghi/camera (docs/tech/02 mục 2.1).</summary>
public interface IDeviceConnector : IAsyncDisposable
{
    Task<DeviceInfo> ProbeAsync(CancellationToken ct);

    Task<IReadOnlyList<Channel>> ListChannelsAsync(CancellationToken ct);

    Uri StreamUri(int channel, bool subStream = true);

    /// <summary>Luồng sự kiện dài hạn, tự kết nối lại. Một luồng cho cả đầu ghi.</summary>
    IAsyncEnumerable<NvrEvent> EventsAsync(CancellationToken ct);

    /// <summary>Ảnh JPEG.</summary>
    Task<byte[]> SnapshotAsync(int channel, CancellationToken ct);

    /// <summary>Còi/đèn trên camera (P2).</summary>
    Task TriggerOutputAsync(int channel, OutputKind kind, TimeSpan duration, CancellationToken ct);
}
