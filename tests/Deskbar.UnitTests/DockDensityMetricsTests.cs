using Deskbar.Core;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class DockDensityMetricsTests
{
    [Theory]
    [InlineData("small", 52, 34)]
    [InlineData("medium", 60, 40)]
    [InlineData("large", 68, 46)]
    [InlineData("unknown", 60, 40)]
    public void DensityKeepsTheDockTaskbarProportioned(
        string size, int expectedHeight, int expectedControlHeight)
    {
        Assert.Equal(expectedHeight, DockDensityMetrics.Height(size));
        Assert.Equal(expectedControlHeight, DockDensityMetrics.ControlHeight(size));
    }
}
