using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class FullscreenLocationTests
{
    [Theory]
    [InlineData(12, 12, 0, 0, true)]
    [InlineData(12, 13, 0, 0, false)]
    [InlineData(0, 0, 0, 0, false)]
    [InlineData(12, 12, -4, 0, false)]
    [InlineData(12, 12, 0, 1, false)]
    public void OnlyForegroundWindowLocationChangesAreRelevant(
        int eventWindow, int foreground, int objectId, int childId, bool expected)
    {
        Assert.Equal(expected, FullscreenMonitor.IsForegroundLocationEvent(
            (nint)eventWindow, (nint)foreground, objectId, childId));
    }

    [Theory]
    [InlineData(12, 12, true, true)]
    [InlineData(12, 13, true, false)]
    [InlineData(12, 12, false, false)]
    [InlineData(0, 0, true, false)]
    public void FullscreenSuppressionAppliesOnlyToTheCoveredMonitor(
        int windowMonitor, int fullscreenMonitor, bool fullscreen, bool expected)
    {
        Assert.Equal(expected, FullscreenMonitor.ShouldSuppress(
            (nint)windowMonitor, (nint)fullscreenMonitor, fullscreen));
    }

    [Theory]
    [InlineData(true, true, 0, 0)]
    [InlineData(true, false, 0, 1)]
    [InlineData(false, true, 1, 0)]
    [InlineData(false, false, 1, 1)]
    public void ActivationDoesNotRevealSuppressedOverlays(
        bool hideDock, bool hideIsland, int expectedDock, int expectedIsland)
    {
        var dock = 0;
        var island = 0;
        App.ActivateUnsuppressedOverlays(hideDock, hideIsland, () => dock++, () => island++);
        Assert.Equal(expectedDock, dock);
        Assert.Equal(expectedIsland, island);
    }
}
