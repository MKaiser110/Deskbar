using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class BatteryChangeDetectorTests
{
    [Fact]
    public void FirstReadingAndOrdinaryPercentageChangesDoNotNotify()
    {
        var detector = new BatteryChangeDetector();

        Assert.Null(detector.Observe(new BatteryStatus(0, 80)));
        Assert.Null(detector.Observe(new BatteryStatus(0, 80)));
        Assert.Null(detector.Observe(new BatteryStatus(0, 79)));
    }

    [Fact]
    public void RisingOrUnknownPercentageDoesNotTriggerLowBatteryThresholds()
    {
        var detector = new BatteryChangeDetector();
        detector.Observe(new BatteryStatus(0, 10));

        Assert.Null(detector.Observe(new BatteryStatus(0, 21)));
        Assert.Null(detector.Observe(new BatteryStatus(0, 255)));
        Assert.Null(detector.Observe(new BatteryStatus(0, 5)));
    }

    [Theory]
    [InlineData(21, 20)]
    [InlineData(11, 10)]
    [InlineData(6, 5)]
    [InlineData(30, 4)]
    public void LowBatteryThresholdCrossingsNotify(byte before, byte after)
    {
        var detector = new BatteryChangeDetector();
        detector.Observe(new BatteryStatus(0, before));

        Assert.Equal($"{after}%", detector.Observe(new BatteryStatus(0, after)));
        Assert.Null(detector.Observe(new BatteryStatus(0, after)));
    }

    [Fact]
    public void ChargingAndLowStatusTransitionsNotify()
    {
        var detector = new BatteryChangeDetector();
        detector.Observe(new BatteryStatus(0, 30));

        Assert.Equal("30% (lädt)", detector.Observe(new BatteryStatus(8, 30)));
        Assert.Equal("30%", detector.Observe(new BatteryStatus(2, 30)));
        Assert.Null(detector.Observe(new BatteryStatus(2, 30)));
        Assert.Equal("30%", detector.Observe(new BatteryStatus(4, 30)));
    }

    [Theory]
    [InlineData(128, 255)]
    [InlineData(255, 40)]
    public void AbsentOrUnknownBatteryResetsTheBaseline(byte flags, byte percent)
    {
        var detector = new BatteryChangeDetector();
        detector.Observe(new BatteryStatus(0, 80));

        Assert.Null(detector.Observe(new BatteryStatus(flags, percent)));
        Assert.Null(detector.Observe(new BatteryStatus(8, 10)));
        Assert.Null(detector.Observe(null));
        Assert.Null(detector.Observe(new BatteryStatus(0, 5)));
    }
}
