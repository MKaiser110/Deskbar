using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class SystemMetricsServiceTests
{
    [Fact]
    public void FirstCpuSampleDoesNotPretendToBeZeroPercent()
    {
        var metrics = new SystemMetricsService();

        Assert.Null(metrics.GetCpuUsagePercent());
    }

    [Fact]
    public void CpuFailureDoesNotHideMemory()
    {
        var error = new InvalidOperationException("CPU unavailable");

        var snapshot = SystemMetricsService.ReadSnapshot(
            true, true, () => throw error, () => 37);

        Assert.Same(error, snapshot.Cpu.Error);
        Assert.Null(snapshot.Cpu.Percent);
        Assert.Equal(37, snapshot.Memory.Percent);
        Assert.Null(snapshot.Memory.Error);
    }

    [Fact]
    public void MemoryFailureDoesNotHideCpu()
    {
        var error = new InvalidOperationException("RAM unavailable");

        var snapshot = SystemMetricsService.ReadSnapshot(
            true, true, () => 42, () => throw error);

        Assert.Equal(42, snapshot.Cpu.Percent);
        Assert.Null(snapshot.Cpu.Error);
        Assert.Same(error, snapshot.Memory.Error);
        Assert.Null(snapshot.Memory.Percent);
    }

    [Fact]
    public void BothFailuresArePreserved()
    {
        var cpuError = new InvalidOperationException("CPU unavailable");
        var memoryError = new InvalidOperationException("RAM unavailable");

        var snapshot = SystemMetricsService.ReadSnapshot(
            true, true, () => throw cpuError, () => throw memoryError);

        Assert.Same(cpuError, snapshot.Cpu.Error);
        Assert.Same(memoryError, snapshot.Memory.Error);
    }

    [Fact]
    public void PendingCpuRemainsPendingAndDisabledMetricsAreNotRead()
    {
        var cpuCalls = 0;
        var memoryCalls = 0;
        var pending = SystemMetricsService.ReadSnapshot(
            true, true, () => null, () => 37);
        var memoryOnly = SystemMetricsService.ReadSnapshot(
            false, true, () => { cpuCalls++; return 42; }, () => 37);
        var cpuOnly = SystemMetricsService.ReadSnapshot(
            true, false, () => 42, () => { memoryCalls++; return 37; });

        Assert.Null(pending.Cpu.Percent);
        Assert.Null(pending.Cpu.Error);
        Assert.Equal(37, pending.Memory.Percent);
        Assert.Equal(37, memoryOnly.Memory.Percent);
        Assert.Equal(42, cpuOnly.Cpu.Percent);
        Assert.Equal(0, cpuCalls);
        Assert.Equal(0, memoryCalls);
    }
}
