using Deskbar.Services;
using Windows.Media.Control;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class MediaSnapshotTests
{
    [Theory]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, false)]
    public void ToggleRequiresTheCommandAppropriateForPlaybackState(
        bool isPlaying, bool canPlay, bool canPause, bool expected)
    {
        var snapshot = new MediaSnapshot("Title", "Artist", isPlaying, false, canPlay, canPause, false, false);

        Assert.Equal(expected, snapshot.CanTogglePlayback);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToggleOnlyPlayerCanBeControlled(bool isPlaying)
    {
        var snapshot = new MediaSnapshot("Title", "Artist", isPlaying, true, false, false, false, false);

        Assert.True(snapshot.CanTogglePlayback);
    }

    [Fact]
    public void NoSessionDisablesMediaCommands()
    {
        Assert.False(MediaSnapshot.Empty.CanTogglePlayback);
        Assert.False(MediaSnapshot.Empty.CanSkipPrevious);
        Assert.False(MediaSnapshot.Empty.CanSkipNext);
    }

    [Fact]
    public async Task CommandsFailExplicitlyWithoutASession()
    {
        using var service = new MediaSessionService();

        await Assert.ThrowsAsync<InvalidOperationException>(service.TogglePlaybackAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(service.SkipPreviousAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(service.SkipNextAsync);
    }

    [Fact]
    public async Task DisposedServiceRejectsOperationsWithoutPublishingSnapshots()
    {
        var service = new MediaSessionService();
        var snapshots = 0;
        service.SnapshotChanged += (_, _) => snapshots++;
        service.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(service.StartAsync);
        await Assert.ThrowsAsync<ObjectDisposedException>(service.RefreshAsync);
        await Assert.ThrowsAsync<ObjectDisposedException>(service.TogglePlaybackAsync);
        await Assert.ThrowsAsync<ObjectDisposedException>(service.SkipPreviousAsync);
        await Assert.ThrowsAsync<ObjectDisposedException>(service.SkipNextAsync);
        Assert.Equal(0, snapshots);
    }

    [Fact]
    public async Task PendingStartupDoesNotUseManagerAfterDisposal()
    {
        var request = new TaskCompletionSource<GlobalSystemMediaTransportControlsSessionManager?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var requestStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var requestCount = 0;
        var service = new MediaSessionService(() =>
        {
            Interlocked.Increment(ref requestCount);
            requestStarted.TrySetResult(true);
            return request.Task;
        });
        var snapshots = 0;
        service.SnapshotChanged += (_, _) => snapshots++;

        var startup = service.StartAsync();
        var concurrentStartup = service.StartAsync();
        await requestStarted.Task;
        Assert.Equal(1, requestCount);

        service.Dispose();
        request.SetResult(null);
        await Task.WhenAll(startup, concurrentStartup);

        Assert.Equal(0, snapshots);
    }
}
