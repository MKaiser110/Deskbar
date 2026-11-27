using Deskbar.Core;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class IslandPeekQueueTests
{
    [Fact]
    public void BatteryUpdatesWaitBehindTimerAndKeepTheLatestValue()
    {
        var queue = new IslandPeekQueue();
        queue.ShowTimer();

        Assert.False(queue.ShowBattery("20%"));
        Assert.False(queue.ShowBattery("10%"));
        Assert.Equal("Timer beendet", queue.Current?.Title);
        queue.Advance();
        Assert.Equal(new IslandPeek("Akku", "10%", false), queue.Current);
        queue.Advance();
        Assert.Null(queue.Current);
    }

    [Fact]
    public void TimerPreemptsBatteryAndStartingAnotherTimerRestoresIt()
    {
        var queue = new IslandPeekQueue();
        Assert.True(queue.ShowBattery("20%"));
        queue.ShowTimer();

        Assert.True(queue.DismissTimer());
        Assert.Equal(new IslandPeek("Akku", "20%", false), queue.Current);
        Assert.False(queue.DismissTimer());
        Assert.Equal("20%", queue.Current?.Detail);
    }

    [Fact]
    public void PendingBatteryPeekTracksLatestValueAndDisappearsWhenUnavailable()
    {
        var queue = new IslandPeekQueue();
        queue.ShowTimer();
        queue.ShowBattery("20%");

        Assert.False(queue.UpdateBattery("19%"));
        queue.Advance();
        Assert.Equal("19%", queue.Current?.Detail);
        Assert.True(queue.UpdateBattery(null));
        Assert.Null(queue.Current);

        queue.ShowTimer();
        queue.ShowBattery("10%");
        Assert.False(queue.UpdateBattery(null));
        queue.Advance();
        Assert.Null(queue.Current);
    }
}
