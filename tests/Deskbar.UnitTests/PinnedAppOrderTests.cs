using Deskbar.Core;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class PinnedAppOrderTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void MovesSelectedAppWithoutMutatingOriginal(int direction)
    {
        var first = new PinnedApp { Name = "First", Path = @"C:\first.exe" };
        var selected = new PinnedApp { Name = "Selected", Path = @"C:\selected.exe" };
        var last = new PinnedApp { Name = "Last", Path = @"C:\last.exe" };
        var original = new List<PinnedApp> { first, selected, last };

        var reordered = DockWindow.ReorderPinnedApps(original, selected, direction);

        Assert.NotNull(reordered);
        Assert.Equal(direction == -1 ? [selected, first, last] : [first, last, selected], reordered);
        Assert.Equal([first, selected, last], original);
    }

    [Fact]
    public void EdgeAndMissingItemsCannotBeMoved()
    {
        var first = new PinnedApp { Name = "First", Path = @"C:\first.exe" };
        var last = new PinnedApp { Name = "Last", Path = @"C:\last.exe" };
        var apps = new List<PinnedApp> { first, last };

        Assert.Null(DockWindow.ReorderPinnedApps(apps, first, -1));
        Assert.Null(DockWindow.ReorderPinnedApps(apps, last, 1));
        Assert.Null(DockWindow.ReorderPinnedApps(apps, new PinnedApp { Name = "Missing", Path = @"C:\missing.exe" }, 1));
    }

    [Fact]
    public async Task ClosingCancelsQueuedPinnedOperationsWithoutTakingTheGate()
    {
        using var gate = new SemaphoreSlim(0, 1);
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        var waiting = DockWindow.WaitForPinnedOperationsAsync(gate, token);

        Assert.False(waiting.IsCompleted);
        lifetime.Cancel();
        lifetime.Dispose();

        Assert.False(await waiting);
        gate.Release();
        Assert.Equal(1, gate.CurrentCount);
        Assert.False(await DockWindow.WaitForPinnedOperationsAsync(gate, token));
        Assert.Equal(1, gate.CurrentCount);
    }

    [Fact]
    public async Task ActivePinnedOperationsAcquireAndReleaseTheGate()
    {
        using var gate = new SemaphoreSlim(1, 1);
        Assert.True(await DockWindow.WaitForPinnedOperationsAsync(gate, CancellationToken.None));
        Assert.Equal(0, gate.CurrentCount);

        gate.Release();
        Assert.Equal(1, gate.CurrentCount);
    }
}
