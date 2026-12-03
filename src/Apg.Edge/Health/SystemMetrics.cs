using System.Diagnostics;
using System.Globalization;

namespace Apg.Edge.Health;

/// <summary>
/// Số đo cho GET /health: CPU % của apg-edge giữa hai lần gọi, RAM % đang dùng của cả máy
/// (Linux đọc /proc/meminfo; nơi khác lấy phần bộ nhớ tiến trình so với tổng), dung lượng trống.
/// </summary>
public sealed class SystemMetrics
{
    private readonly Lock _gate = new();
    private TimeSpan _lastCpu;
    private long _lastTicks;

    public double CpuPercent()
    {
        using var p = Process.GetCurrentProcess();
        lock (_gate)
        {
            var cpu = p.TotalProcessorTime;
            var now = Stopwatch.GetTimestamp();
            double result = 0;
            if (_lastTicks != 0)
            {
                var wall = Stopwatch.GetElapsedTime(_lastTicks, now).TotalMilliseconds;
                result = wall <= 0 ? 0 : (cpu - _lastCpu).TotalMilliseconds / wall / Environment.ProcessorCount * 100;
            }

            _lastCpu = cpu;
            _lastTicks = now;
            return Math.Round(Math.Clamp(result, 0, 100), 1);
        }
    }

    public static double RamPercent()
    {
        if (File.Exists("/proc/meminfo"))
        {
            var kv = File.ReadAllLines("/proc/meminfo")
                .Select(l => l.Split(':', 2))
                .Where(a => a.Length == 2)
                .ToDictionary(a => a[0], a => long.TryParse(a[1].Trim().Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0, StringComparer.Ordinal);
            if (kv.TryGetValue("MemTotal", out var total) && total > 0 && kv.TryGetValue("MemAvailable", out var avail))
            {
                return Math.Round((total - avail) * 100.0 / total, 1);
            }
        }

        var totalBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        using var p = Process.GetCurrentProcess();
        return totalBytes <= 0 ? 0 : Math.Round(p.WorkingSet64 * 100.0 / totalBytes, 1);
    }
}
