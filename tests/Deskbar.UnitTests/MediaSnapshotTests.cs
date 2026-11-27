using Deskbar.Services;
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
}
