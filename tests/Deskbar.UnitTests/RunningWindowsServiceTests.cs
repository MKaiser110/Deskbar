using Deskbar.Core;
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

    [Fact]
    public void GroupsRunningWindowsByProcessName()
    {
        var windows = new RunningWindow[]
        {
            new((nint)1, "Editor - first", "Editor"),
            new((nint)2, "Browser", "Browser"),
            new((nint)3, "Editor - second", "editor")
        };

        var groups = RunningWindowsService.GroupByProcess(windows);

        Assert.Equal(["Browser", "Editor"], groups.Select(group => group.ProcessName));
        Assert.Equal(["Editor - first", "Editor - second"], groups[1].Windows.Select(window => window.Title));
    }

    [Fact]
    public void PinnedAppMatchesOpenWindowsAndOmitsItsRunningGroup()
    {
        var pinned = new PinnedApp { Name = "Editor", Path = @"C:\Apps\editor.exe" };
        var windows = new RunningWindow[]
        {
            new((nint)1, "Editor - first", "editor"),
            new((nint)2, "Editor - second", "Editor"),
            new((nint)3, "Browser", "Browser")
        };

        var pinnedWindows = DockWindow.FindPinnedAppWindows(pinned, windows);
        var unpinnedApps = DockWindow.GetUnpinnedRunningApps(windows, [pinned]);

        Assert.Equal(2, pinnedWindows.Count);
        Assert.Equal("Browser", Assert.Single(unpinnedApps).ProcessName);
    }

    [Theory]
    [InlineData(0x8000)]
    [InlineData(0x8001)]
    [InlineData(0x8002)]
    [InlineData(0x8003)]
    [InlineData(0x800C)]
    public void MonitorsTopLevelWindowLifecycleEvents(uint eventType)
    {
        Assert.True(RunningWindowsMonitor.ShouldRefreshWindowSnapshot(
            eventType, (nint)42, objectId: 0, childId: 0, processId: 100, ownProcessId: 200));
    }

    [Fact]
    public void IgnoresChildOwnAndUnsupportedWindowEvents()
    {
        Assert.False(RunningWindowsMonitor.ShouldRefreshWindowSnapshot(
            0x8000, (nint)42, objectId: 1, childId: 0, processId: 100, ownProcessId: 200));
        Assert.False(RunningWindowsMonitor.ShouldRefreshWindowSnapshot(
            0x8000, (nint)42, objectId: 0, childId: 1, processId: 100, ownProcessId: 200));
        Assert.False(RunningWindowsMonitor.ShouldRefreshWindowSnapshot(
            0x8000, (nint)42, objectId: 0, childId: 0, processId: 200, ownProcessId: 200));
        Assert.False(RunningWindowsMonitor.ShouldRefreshWindowSnapshot(
            0x8004, (nint)42, objectId: 0, childId: 0, processId: 100, ownProcessId: 200));
        Assert.False(RunningWindowsMonitor.ShouldRefreshWindowSnapshot(
            0x8000, nint.Zero, objectId: 0, childId: 0, processId: 100, ownProcessId: 200));
    }
}
