namespace Apg.Edge.Health;

/// <summary>
/// OB-5: 10 phút một lần kiểm loại mạng. Mạng bị đổi về Công cộng (Windows hay đổi khi cắm lại modem, đổi Wi-Fi) thì báo
/// <c>network</c> suy giảm, hiện ở trang Hệ thống và dải trạng thái màn quầy, vì điện thoại trong quán sẽ không vào được.
/// </summary>
public sealed class NetworkWatch(INetworkProfiles net, Engine.GuardEngine engine, ILogger<NetworkWatch> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            try
            {
                var blocked = (await net.ListAsync(stoppingToken).ConfigureAwait(false)).Where(p => p.BlocksPhones).ToList();
                engine.SetComponentStatus("network", blocked.Count == 0 ? Api.ComponentStatus.Ok : Api.ComponentStatus.Degraded,
                    blocked.Count == 0 ? null : "network_public",
                    blocked.Count == 0 ? null : $"Mạng {string.Join(", ", blocked.Select(b => b.InterfaceAlias))} đang ở Công cộng: điện thoại trong quán không vào được màn quầy");
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
            {
                log.LogDebug(e, "Không đọc được loại mạng");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
