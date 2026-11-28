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
        Assert.Equal(new IslandPeek("Akku", "10%", IslandPeekKind.Battery), queue.Current);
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
        Assert.Equal(new IslandPeek("Akku", "20%", IslandPeekKind.Battery), queue.Current);
        Assert.False(queue.DismissTimer());
        Assert.Equal("20%", queue.Current?.Detail);
    }

    [Fact]
    public void VolumeKeepsLatestValueBehindTimerAndBattery()
    {
        var queue = new IslandPeekQueue();
        Assert.True(queue.ShowVolume("30%"));
        Assert.True(queue.ShowBattery("20%"));
        queue.ShowTimer();
        Assert.False(queue.ShowVolume("40%"));
        Assert.False(queue.ShowVolume("50%"));

        queue.Advance();
        Assert.Equal(IslandPeekKind.Battery, queue.Current?.Kind);
        queue.Advance();
        Assert.Equal(new IslandPeek("Lautstärke", "50%", IslandPeekKind.Volume), queue.Current);
        queue.Advance();
        Assert.Null(queue.Current);
    }

    [Fact]
    public void DismissingVolumeDoesNotRemoveHigherPriorityPeeks()
    {
        var queue = new IslandPeekQueue();
        queue.ShowTimer();
        queue.ShowVolume("50%");
        Assert.False(queue.DismissVolume());
        Assert.Equal(IslandPeekKind.Timer, queue.Current?.Kind);
        queue.Advance();
        Assert.Null(queue.Current);

        queue.ShowVolume("50%");
        Assert.True(queue.DismissVolume());
        Assert.Null(queue.Current);
    }

    [Fact]
    public void RemovingUnavailableBatteryRevealsPendingVolume()
    {
        var queue = new IslandPeekQueue();
        queue.ShowBattery("20%");
        queue.ShowVolume("50%");

        Assert.True(queue.UpdateBattery(null));
        Assert.Equal(IslandPeekKind.Volume, queue.Current?.Kind);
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

    [Fact]
    public void LocalNotificationWaitsBehindHigherPriorityPeek()
    {
        var queue = new IslandPeekQueue();
        queue.ShowTimer();
        Assert.False(queue.ShowNotification("Deskbar", "Aktiviert"));

        queue.Advance();
        Assert.Equal(new IslandPeek("Deskbar", "Aktiviert", IslandPeekKind.Notification), queue.Current);
        queue.Advance();
        Assert.Null(queue.Current);
    }

    [Fact]
    public void NotificationReplacesAnotherNotificationAndCanBeDismissed()
    {
        var queue = new IslandPeekQueue();
        Assert.True(queue.ShowNotification("Deskbar", "Aktiviert"));
        Assert.True(queue.ShowNotification("Deskbar", "Einstellungen gespeichert"));
        Assert.True(queue.DismissNotification());
        Assert.Null(queue.Current);
    }

    [Fact]
    public void BrightnessWaitsBehindVolumeAndDoesNotReplaceNotifications()
    {
        var queue = new IslandPeekQueue();
        Assert.True(queue.ShowVolume("50%"));
        Assert.False(queue.ShowBrightness("60%"));
        queue.Advance();
        Assert.Equal(new IslandPeek("Helligkeit", "60%", IslandPeekKind.Brightness), queue.Current);
        queue.Advance();
        Assert.Null(queue.Current);
    }
}
