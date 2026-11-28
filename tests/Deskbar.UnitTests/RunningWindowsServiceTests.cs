using Deskbar.Platform.Windows;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class RunningWindowsServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoresOnlyMinimizedWindowsBeforeActivating(bool minimized)
    {
        var window = new RunningWindow((nint)42, "Example", "Example");
        var calls = new List<string>();

        RunningWindowsService.Activate(
            window,
            handle =>
            {
                Assert.Equal(window.Handle, handle);
                return minimized;
            },
            handle =>
            {
                Assert.Equal(window.Handle, handle);
                calls.Add("restore");
            },
            handle =>
            {
                Assert.Equal(window.Handle, handle);
                calls.Add("foreground");
                return true;
            });

        Assert.Equal(minimized ? ["restore", "foreground"] : ["foreground"], calls);
    }

    [Fact]
    public void ReportsForegroundDenial()
    {
        var window = new RunningWindow((nint)42, "Example", "Example");

        var error = Assert.Throws<InvalidOperationException>(() =>
            RunningWindowsService.Activate(window, _ => false, _ => Assert.Fail("Unexpected restore"), _ => false));

        Assert.Contains("Example", error.Message);
    }

    [Fact]
    public void RejectsInvalidHandleBeforeCallingWindows()
    {
        var window = new RunningWindow(nint.Zero, "Example", "Example");

        Assert.Throws<ArgumentException>(() =>
            RunningWindowsService.Activate(
                window,
                _ => throw new InvalidOperationException("Unexpected minimize query"),
                _ => throw new InvalidOperationException("Unexpected restore"),
                _ => throw new InvalidOperationException("Unexpected activation")));
    }
}
