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
}
