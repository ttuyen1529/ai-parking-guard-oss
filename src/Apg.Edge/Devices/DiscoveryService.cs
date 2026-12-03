using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Apg.Connectors.Discovery;
using Apg.Core;
using Apg.Edge.Api;

namespace Apg.Edge.Devices;

/// <summary>
/// Dò thiết bị trong LAN (06 mục 6.5 /discovery/scans): WS-Discovery cho thiết bị ONVIF, cộng quét cổng
/// 80/554/8000/37777 trên các dải /24 của máy (thiết bị tắt multicast vẫn thấy). Đoán hãng theo cổng đặc trưng
/// (8000 Hikvision/Ezviz SDK, 37777 Dahua) và tên trong scope ONVIF. Công việc giữ trong RAM 1 giờ.
/// </summary>
public sealed class DiscoveryService(TimeProvider time, ILogger<DiscoveryService> log)
{
    public static readonly IReadOnlyList<int> DefaultPorts = [80, 554, 8000, 37777];
    private const int MaxHosts = 1024;

    private readonly ConcurrentDictionary<string, Job> _jobs = new(StringComparer.Ordinal);

    public DiscoveryJobDto Start(DiscoveryRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var subnets = req.Subnets is { Count: > 0 } s ? s : LocalSubnets();
        var hosts = subnets.SelectMany(Expand).Distinct().Take(MaxHosts).ToList();
        var ports = req.Ports is { Count: > 0 } p ? p.Where(x => x is > 0 and < 65536).Distinct().ToList() : [.. DefaultPorts];
        var job = new Job(Ids.New("scan", time), time.GetUtcNow(), subnets);
        foreach (var old in _jobs.Values.Where(j => time.GetUtcNow() - j.StartedAt > TimeSpan.FromHours(1)).ToList())
        {
            _jobs.TryRemove(old.Id, out _);
        }

        _jobs[job.Id] = job;
        _ = Task.Run(() => RunAsync(job, hosts, ports, onvif: req.Subnets is not { Count: > 0 }));
        return job.ToDto();
    }

    public DiscoveryJobDto? Get(string id) => _jobs.TryGetValue(id, out var j) ? j.ToDto() : null;

    /// <summary>Chuỗi CIDR → danh sách IP (bỏ địa chỉ mạng và broadcast). Chỉ nhận /22 trở xuống để không quét cả mạng lớn.</summary>
    internal static IEnumerable<IPAddress> Expand(string cidr)
    {
        var parts = cidr.Split('/');
        if (!IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            yield break;
        }

        var prefix = parts.Length > 1 && int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var pl) ? pl : 32;
        if (prefix is < 22 or > 32)
        {
            yield break;
        }

        var b = ip.GetAddressBytes();
        var value = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        var mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        var network = value & mask;
        var count = 1u << (32 - prefix);
        if (count == 1)
        {
            yield return ip;
            yield break;
        }

        for (var i = 1u; i < count - 1; i++)
        {
            var v = network + i;
            yield return new IPAddress([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
        }
    }

    /// <summary>Dải /24 của mọi card mạng đang chạy, bỏ loopback và card ảo (docker, VPN).</summary>
    internal static IReadOnlyList<string> LocalSubnets()
    {
        string[] virtualPrefixes = ["docker", "br-", "veth", "virbr", "tun", "tap", "tailscale", "zt", "wg", "vEthernet"];
        var result = new List<string>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                || virtualPrefixes.Any(p => ni.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                {
                    var b = ua.Address.GetAddressBytes();
                    result.Add($"{b[0]}.{b[1]}.{b[2]}.0/24");
                }
            }
        }

        return [.. result.Distinct(StringComparer.Ordinal)];
    }

    private async Task RunAsync(Job job, IReadOnlyList<IPAddress> hosts, IReadOnlyList<int> ports, bool onvif)
    {
        try
        {
            var onvifTask = onvif ? WsDiscovery.ProbeAsync(TimeSpan.FromSeconds(3), CancellationToken.None) : Task.FromResult<IReadOnlyList<DiscoveredDevice>>([]);
            using var gate = new SemaphoreSlim(64);
            var scans = hosts.Select(async h =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    var open = new List<int>();
                    foreach (var p in ports)
                    {
                        if (await PortOpen(h, p).ConfigureAwait(false))
                        {
                            open.Add(p);
                        }
                    }

                    if (open.Count > 0)
                    {
                        job.Add(h.ToString(), open, null);
                    }
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(scans).ConfigureAwait(false);

            IReadOnlyList<DiscoveredDevice> onvifFound;
            try
            {
                onvifFound = await onvifTask.ConfigureAwait(false);
            }
            catch (SocketException ex)
            {
                log.LogWarning(ex, "WS-Discovery không chạy được (multicast bị chặn?)");
                onvifFound = [];
            }

            foreach (var d in onvifFound)
            {
                job.Add(d.Address.ToString(), [], d);
            }
        }
#pragma warning disable CA1031 // lỗi dò không được làm sập dịch vụ; ghi vào trạng thái công việc
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.LogError(ex, "Dò thiết bị lỗi");
        }
        finally
        {
            job.Finish(time.GetUtcNow());
        }
    }

    private static async Task<bool> PortOpen(IPAddress host, int port)
    {
        using var tcp = new TcpClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        try
        {
            await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    private sealed class Job(string id, DateTimeOffset startedAt, IReadOnlyList<string> scanned)
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, (HashSet<int> Ports, DiscoveredDevice? Onvif)> _found = new(StringComparer.Ordinal);
        private DateTimeOffset? _finished;

        public string Id { get; } = id;

        public DateTimeOffset StartedAt { get; } = startedAt;

        public void Add(string host, IEnumerable<int> ports, DiscoveredDevice? onvif)
        {
            lock (_gate)
            {
                if (!_found.TryGetValue(host, out var cur))
                {
                    cur = ([], null);
                }

                cur.Ports.UnionWith(ports);
                _found[host] = (cur.Ports, onvif ?? cur.Onvif);
            }
        }

        public void Finish(DateTimeOffset at)
        {
            lock (_gate)
            {
                _finished = at;
            }
        }

        public DiscoveryJobDto ToDto()
        {
            lock (_gate)
            {
                return new DiscoveryJobDto(Id, _finished is null ? "running" : "done", StartedAt, _finished, scanned,
                    [.. _found.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new DiscoveredDto(kv.Key, Guess(kv.Value.Ports, kv.Value.Onvif),
                        Model(kv.Value.Onvif), kv.Value.Onvif is not null, [.. kv.Value.Ports.Order()]))]);
            }
        }

        private static string? Guess(HashSet<int> ports, DiscoveredDevice? onvif)
        {
            var scopes = string.Join(' ', onvif?.Scopes ?? []).ToUpperInvariant();
            if (scopes.Contains("HIKVISION", StringComparison.Ordinal) || scopes.Contains("EZVIZ", StringComparison.Ordinal) || ports.Contains(8000))
            {
                return scopes.Contains("EZVIZ", StringComparison.Ordinal) ? "ezviz" : "hikvision";
            }

            if (scopes.Contains("DAHUA", StringComparison.Ordinal) || ports.Contains(37777))
            {
                return "dahua";
            }

            return onvif is not null ? "onvif" : null;
        }

        private static string? Model(DiscoveredDevice? d) =>
            d?.Scopes.Select(Uri.UnescapeDataString).FirstOrDefault(s => s.Contains("/hardware/", StringComparison.Ordinal)) is { } hw
                ? hw[(hw.LastIndexOf('/') + 1)..]
                : null;
    }
}
