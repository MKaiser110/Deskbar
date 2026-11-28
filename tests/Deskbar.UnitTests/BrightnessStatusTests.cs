using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class BrightnessStatusTests
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    public void NormalizesWmiBrightnessPercent(int input, int expected)
    {
        Assert.Equal(expected, BrightnessStatus.Normalize(input));
    }

    [Fact]
    public void DescribesBrightness()
    {
        Assert.Equal("73%", new BrightnessStatus(73).Describe());
    }
}
