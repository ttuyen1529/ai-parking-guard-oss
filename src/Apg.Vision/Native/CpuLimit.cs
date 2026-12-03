using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Apg.Vision.Native;

/// <summary>
/// docs/tech/07 mục 7.3: apg-vision tự vào một Job Object giới hạn CPU (mặc định 50% tổng) để không làm chậm phần mềm bán hàng.
/// Tiến trình con (ffmpeg giải mã, bộ đệm clip) tự nằm trong cùng job, và chết theo khi apg-vision chết (KILL_ON_JOB_CLOSE).
/// Không cần quyền admin. Chỉ có trên Windows; nơi khác là no-op.
/// </summary>
public sealed class CpuLimit : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const int JobObjectCpuRateControlInformation = 15;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const uint CpuRateControlEnable = 0x1;
    private const uint CpuRateControlHardCap = 0x4;

    private readonly IntPtr _job;

    private CpuLimit(IntPtr job, int percent)
    {
        _job = job;
        Percent = percent;
    }

    public int Percent { get; }

    /// <summary>Tạo job giới hạn <paramref name="percent"/>% tổng CPU của máy (1–100). Null nếu không phải Windows.</summary>
    public static CpuLimit? Create(int percent)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(percent, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObject");
        }

        var ext = new JobObjectExtendedLimit { BasicLimitInformation = new JobObjectBasicLimit { LimitFlags = JobObjectLimitKillOnJobClose } };
        var rate = new JobObjectCpuRateControl { ControlFlags = CpuRateControlEnable | CpuRateControlHardCap, CpuRate = (uint)(percent * 100) };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref ext, (uint)Marshal.SizeOf<JobObjectExtendedLimit>())
            || !SetInformationJobObject(job, JobObjectCpuRateControlInformation, ref rate, (uint)Marshal.SizeOf<JobObjectCpuRateControl>()))
        {
            var err = Marshal.GetLastWin32Error();
            CloseHandle(job);
            throw new Win32Exception(err, "SetInformationJobObject");
        }

        return new CpuLimit(job, percent);
    }

    /// <summary>Cho một tiến trình vào job (tiến trình con nó tạo sau đó cũng vào theo).</summary>
    public void Assign(Process p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (!AssignProcessToJobObject(_job, p.Handle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "AssignProcessToJobObject");
        }
    }

    public void Dispose() => CloseHandle(_job);

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimit
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimit
    {
        public JobObjectBasicLimit BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectCpuRateControl
    {
        public uint ControlFlags;
        public uint CpuRate;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JobObjectExtendedLimit info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JobObjectCpuRateControl info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
