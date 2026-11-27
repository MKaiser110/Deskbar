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
}
