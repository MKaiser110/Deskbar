using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class BatteryStatusTests
{
    [Theory]
    [InlineData(128, 255, "Kein Akku")]
    [InlineData(255, 255, "unbekannt")]
    [InlineData(255, 72, "72%")]
    [InlineData(8, 72, "72% (lädt)")]
    [InlineData(0, 0, "0%")]
    [InlineData(0, 101, "unbekannt")]
    public void DescribesReportedBatteryStatus(byte flags, byte percent, string expected)
    {
        Assert.Equal(expected, new BatteryStatus(flags, percent).Describe());
    }
}
