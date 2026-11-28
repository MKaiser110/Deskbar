using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class WindowPlacementTests
{
    [Fact]
    public void CalendarAddsSpaceOnlyWhenIslandIsExpanded()
    {
        var compact = WindowPlacement.GetIslandSize(false, false);
        var compactWithCalendar = WindowPlacement.GetIslandSize(false, true);
        var expanded = WindowPlacement.GetIslandSize(true, false);
        var calendar = WindowPlacement.GetIslandSize(true, true);

        Assert.Equal(compact, compactWithCalendar);
        Assert.Equal(expanded.Width, calendar.Width);
        Assert.True(calendar.Height > expanded.Height);

        var smallMonitor = new DisplayMonitor("small", 0, 0, 320, 240, 0, 0, 320, 240, true);
        Assert.Equal((320, 240), WindowPlacement.ClampToWorkArea(smallMonitor, calendar.Width, calendar.Height));
    }

    [Theory]
    [InlineData(96, 156, 156)]
    [InlineData(144, 156, 234)]
    [InlineData(192, 62, 124)]
    public void DipValuesScaleWithWindowDpi(uint dpi, int dip, int expected)
    {
        Assert.Equal(expected, WindowPlacement.ScaleDipToPixels(dip, dpi));
    }

    [Fact]
    public void WindowSizeIsClampedToWorkArea()
    {
        var monitor = CreateMonitor();

        Assert.Equal((800, 600),
            WindowPlacement.ClampToWorkArea(monitor, 1200, 900));
        Assert.Equal((1, 1),
            WindowPlacement.ClampToWorkArea(monitor, 0, -20));
    }

    [Fact]
    public void TopAndBottomPositionsStayInsideTheWorkArea()
    {
        var monitor = CreateMonitor();

        Assert.Equal((-200, 20),
            WindowPlacement.CalculatePosition(monitor, 1000, 100, 20, true));
        Assert.Equal((-200, 480),
            WindowPlacement.CalculatePosition(monitor, 1000, 100, 20, false));
    }

    [Theory]
    [InlineData(18, 10, true, -98)]
    [InlineData(18, 10, false, -100)]
    [InlineData(30, 10, true, -100)]
    [InlineData(30, 10, false, -100)]
    [InlineData(18, -10, true, -100)]
    [InlineData(18, -10, false, -98)]
    public void EdgeOffsetNeverPushesAWindowOutsideASmallWorkArea(int height, int offset, bool top, int expectedY)
    {
        var monitor = new DisplayMonitor("small", -50, -100, 100, 20, -50, -100, 100, 20, true);

        var position = WindowPlacement.CalculatePosition(monitor, 40, height, offset, top);

        Assert.Equal((-20, expectedY), position);
    }

    [Fact]
    public void ZeroDpiIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => WindowPlacement.ScaleDipToPixels(100, 0));
    }

    private static DisplayMonitor CreateMonitor() => new(
        @"\\.\DISPLAY1",
        X: -200,
        Y: 0,
        Width: 1000,
        Height: 700,
        WorkX: -200,
        WorkY: 0,
        WorkWidth: 800,
        WorkHeight: 600,
        IsPrimary: true);
}
