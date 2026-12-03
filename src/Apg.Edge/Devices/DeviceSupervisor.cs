using Apg.Connectors.Streaming;
using Apg.Edge.Api;
using Apg.Edge.Db;
using Apg.Edge.Engine;

namespace Apg.Edge.Devices;

/// <summary>
/// Giữ một <see cref="NvrEventSubscription"/> cho mỗi thiết bị trong DB, đẩy sự kiện vào <see cref="GuardEngine"/>
/// và đổi trạng thái thành <c>system.status</c> (nvr_events_down, device_auth_failed).
/// Gọi <see cref="Reload"/> sau khi thêm/xóa/sửa thiết bị.
/// </summary>
public sealed class DeviceSupervisor(DeviceStore devices, GuardEngine engine, EdgeOptions options, TimeProvider time, ILogger<DeviceSupervisor> log)
    : BackgroundService
{
    private readonly Dictionary<string, (CancellationTokenSource Cts, Task Run)> _running = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _reload = new(0);

    public void Reload() => _reload.Release();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.DisableDeviceConnections)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            Sync(stoppingToken);
            try
            {
                await _reload.WaitAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        foreach (var (cts, _) in _running.Values)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        await Task.WhenAll(_running.Values.Select(r => r.Run)).ConfigureAwait(false);
    }

    private void Sync(CancellationToken stoppingToken)
    {
        var wanted = devices.Devices().ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var id in _running.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
        {
            _running[id].Cts.Cancel();
            _running.Remove(id);
            engine.SetComponentStatus($"device:{id}", ComponentStatus.Ok, null, null);
        }

        foreach (var (id, dev) in wanted)
        {
            if (_running.ContainsKey(id))
            {
                continue;
            }

            var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            _running[id] = (cts, Task.Run(() => RunAsync(dev, cts.Token), CancellationToken.None));
        }
    }

    private async Task RunAsync(DeviceStore.DeviceRow dev, CancellationToken ct)
    {
        if (dev.Vendor is "onvif")
        {
            await RunOnvifAsync(dev, ct).ConfigureAwait(false);
            return;
        }

        IEventProtocol protocol = dev.Vendor switch
        {
            "dahua" => DahuaProtocol.Instance,
            _ => HikvisionProtocol.Instance,
        };
        var opts = protocol is DahuaProtocol ? EventStreamOptions.ForDahua() : EventStreamOptions.ForHikvision();
        using var http = NvrHttpClient.Create(dev.BaseUri, dev.Username, devices.Password(dev));
        var component = $"device:{dev.Id}";
        var sub = new NvrEventSubscription(http, protocol, dev.Id, opts, time, s =>
        {
            switch (s.Status)
            {
                case StreamStatus.Connected:
                    devices.SetDeviceStatus(dev.Id, "online");
                    devices.SetCamerasStatus(dev.Id, "online");
                    engine.Invalidate();
                    engine.SetComponentStatus(component, ComponentStatus.Ok, null, null);
                    break;
                case StreamStatus.EventsDown:
                    devices.SetDeviceStatus(dev.Id, "offline");
                    devices.SetCamerasStatus(dev.Id, "offline");
                    engine.Invalidate();
                    engine.SetComponentStatus(component, ComponentStatus.Down, "nvr_events_down", s.Detail);
                    break;
                case StreamStatus.AuthFailed:
                    devices.SetDeviceStatus(dev.Id, "auth_failed");
                    engine.SetComponentStatus(component, ComponentStatus.Down, "device_auth_failed", s.Detail);
                    break;
            }
        });

        try
        {
            await foreach (var ev in sub.EventsAsync(ct).ConfigureAwait(false))
            {
                engine.Post(dev.Id, ev);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // thiết bị bị xóa hoặc dịch vụ dừng
        }
#pragma warning disable CA1031 // một thiết bị lỗi không được làm sập dịch vụ
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Luồng sự kiện của {Device} dừng bất thường", dev.Id);
        }
    }

    /// <summary>Camera/đầu ghi hãng khác: sự kiện ONVIF PullPoint (TUY-109), cùng cách báo trạng thái như Hikvision/Dahua.</summary>
    private async Task RunOnvifAsync(DeviceStore.DeviceRow dev, CancellationToken ct)
    {
        using var http = NvrHttpClient.Create(dev.BaseUri, dev.Username, devices.Password(dev));
        http.Timeout = TimeSpan.FromSeconds(30);
        var soap = new Apg.Connectors.Onvif.OnvifSoap(http, dev.Username, devices.Password(dev), time);
        var events = new Apg.Connectors.Onvif.OnvifPullPointEvents(soap, dev.Id, new EventStreamOptions(), time, s => OnStatus(dev, s));
        try
        {
            await foreach (var ev in events.EventsAsync(ct).ConfigureAwait(false))
            {
                engine.Post(dev.Id, ev);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // thiết bị bị xóa hoặc dịch vụ dừng
        }
#pragma warning disable CA1031 // một thiết bị lỗi không được làm sập dịch vụ
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Luồng sự kiện ONVIF của {Device} dừng bất thường", dev.Id);
        }
    }

    private void OnStatus(DeviceStore.DeviceRow dev, StreamStatusChange s)
    {
        var component = $"device:{dev.Id}";
        switch (s.Status)
        {
            case StreamStatus.Connected:
                devices.SetDeviceStatus(dev.Id, "online");
                devices.SetCamerasStatus(dev.Id, "online");
                engine.Invalidate();
                engine.SetComponentStatus(component, ComponentStatus.Ok, null, null);
                break;
            case StreamStatus.EventsDown:
                devices.SetDeviceStatus(dev.Id, "offline");
                devices.SetCamerasStatus(dev.Id, "offline");
                engine.Invalidate();
                engine.SetComponentStatus(component, ComponentStatus.Down, "nvr_events_down", s.Detail);
                break;
            case StreamStatus.AuthFailed:
                devices.SetDeviceStatus(dev.Id, "auth_failed");
                engine.SetComponentStatus(component, ComponentStatus.Down, "device_auth_failed", s.Detail);
                break;
        }
    }

    public override void Dispose()
    {
        _reload.Dispose();
        foreach (var (cts, _) in _running.Values)
        {
            cts.Dispose();
        }

        base.Dispose();
    }
}
