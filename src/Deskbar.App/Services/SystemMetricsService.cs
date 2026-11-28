using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Deskbar.Services;

public sealed class SystemMetricsService
{
    private static readonly Func<double> MemoryReader = GetMemoryUsagePercent;
    private readonly Func<double?> _cpuReader;
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private bool _hasSample;

    public SystemMetricsService()
    {
        _cpuReader = GetCpuUsagePercent;
    }

    internal SystemMetricsSnapshot ReadSnapshot(bool includeCpu, bool includeMemory) =>
        ReadSnapshot(includeCpu, includeMemory, _cpuReader, MemoryReader);

    internal static SystemMetricsSnapshot ReadSnapshot(
        bool includeCpu,
        bool includeMemory,
        Func<double?> readCpu,
        Func<double> readMemory) =>
        new(includeCpu ? ReadCpuMetric(readCpu) : default, includeMemory ? ReadMemoryMetric(readMemory) : default);

    private static CpuMetricReading ReadCpuMetric(Func<double?> read)
    {
        try
        {
            return new CpuMetricReading(read(), null);
        }
        catch (Exception exception)
        {
            return new CpuMetricReading(null, exception);
        }
    }

    private static MemoryMetricReading ReadMemoryMetric(Func<double> read)
    {
        try
        {
            return new MemoryMetricReading(read(), null);
        }
        catch (Exception exception)
        {
            return new MemoryMetricReading(null, exception);
        }
    }

    public double? GetCpuUsagePercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not read system CPU times.");
        }

        var idleValue = ToUInt64(idle);
        var kernelValue = ToUInt64(kernel);
        var userValue = ToUInt64(user);
        var valid = _hasSample && idleValue >= _previousIdle &&
            kernelValue >= _previousKernel && userValue >= _previousUser;
        var idleDelta = valid ? idleValue - _previousIdle : 0;
        var kernelDelta = valid ? kernelValue - _previousKernel : 0;
        var userDelta = valid ? userValue - _previousUser : 0;
        _previousIdle = idleValue;
        _previousKernel = kernelValue;
        _previousUser = userValue;
        _hasSample = true;
        if (!valid || ulong.MaxValue - kernelDelta < userDelta)
        {
            return null;
        }

        var totalDelta = kernelDelta + userDelta;
        return totalDelta == 0 || idleDelta > totalDelta
            ? null
            : Math.Clamp(100d * (totalDelta - idleDelta) / totalDelta, 0d, 100d);
    }

    public static double GetMemoryUsagePercent()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not read system memory status.");
        }

        if (status.TotalPhysical == 0 || status.AvailablePhysical > status.TotalPhysical)
        {
            throw new InvalidDataException("Windows returned invalid physical memory values.");
        }

        return 100d * (status.TotalPhysical - status.AvailablePhysical) / status.TotalPhysical;
    }

    private static ulong ToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME time) =>
        ((ulong)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME idleTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME kernelTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME userTime);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}

internal readonly record struct CpuMetricReading(double? Percent, Exception? Error);

internal readonly record struct MemoryMetricReading(double? Percent, Exception? Error);

internal readonly record struct SystemMetricsSnapshot(CpuMetricReading Cpu, MemoryMetricReading Memory);
