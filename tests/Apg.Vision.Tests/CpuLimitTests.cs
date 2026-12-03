using System.Diagnostics;
using Apg.Vision.Native;

namespace Apg.Vision.Tests;

/// <summary>Job Object giới hạn CPU (TUY-115, docs/tech/07 mục 7.3). Chỉ chạy trên Windows.</summary>
public sealed class CpuLimitTests
{
    [Fact]
    public void Hard_cap_throttles_a_busy_child_and_kills_it_when_the_job_closes()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(CpuLimit.Create(50));
            return;
        }

        // Một luồng quay vòng liên tục; giới hạn 2% tổng CPU thì chỉ được ~0,02 × số nhân giây CPU mỗi giây.
        var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"while ($true) { }\"") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            var job = CpuLimit.Create(2)!;
            job.Assign(p);
            var cpu0 = p.TotalProcessorTime;
            Thread.Sleep(3000);
            p.Refresh();
            var used = (p.TotalProcessorTime - cpu0).TotalSeconds;
            var cap = 0.02 * Environment.ProcessorCount * 3;
            Assert.True(used < Math.Max(cap * 2.5, 0.6), $"dùng {used:0.00} s CPU trong 3 s, trần ~{cap:0.00} s");

            job.Dispose(); // đóng handle cuối: tiến trình trong job bị giết
            Assert.True(p.WaitForExit(5000));
        }
        finally
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
    }

    [Fact]
    public void Rejects_out_of_range_percent()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuLimit.Create(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => CpuLimit.Create(101));
        }
    }
}
