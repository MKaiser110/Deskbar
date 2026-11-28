using Deskbar.Core;
using System.Diagnostics;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CountdownTimingTests
{
    [Theory]
    [InlineData("0", "1", 1)]
    [InlineData("0", "59", 59)]
    [InlineData("1", "15", 75)]
    [InlineData("1440", "0", 86400)]
    [InlineData(" 5 ", "0", 300)]
    public void ParsesValidMinuteAndSecondDurations(string minutes, string seconds, int totalSeconds)
    {
        Assert.True(CountdownTiming.TryParseDuration(minutes, seconds, out var duration));
        Assert.Equal(TimeSpan.FromSeconds(totalSeconds), duration);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("1440", "1")]
    [InlineData("1441", "0")]
    [InlineData("1", "60")]
    [InlineData("-1", "30")]
    [InlineData("1", "-1")]
    [InlineData("", "5")]
    [InlineData("1", "")]
    [InlineData("999999999999999", "0")]
    public void RejectsInvalidOrOutOfRangeDurations(string minutes, string seconds)
    {
        Assert.False(CountdownTiming.TryParseDuration(minutes, seconds, out _));
    }

    [Theory]
    [InlineData(3660, "61:00")]
    [InlineData(86400, "1440:00")]
    [InlineData(0.1, "00:01")]
    [InlineData(-1, "00:00")]
    public void RemainingTimeIncludesAllMinutesAndRoundsUp(double seconds, string expected)
    {
        Assert.Equal(expected, CountdownTiming.FormatRemaining(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void HiddenCountdownSchedulesItsDeadlineWithoutPolling()
    {
        var remaining = TimeSpan.FromMinutes(5);
        Assert.Equal(remaining, CountdownTiming.NextInterval(remaining, false, false));
        Assert.Equal(TimeSpan.FromMilliseconds(1), CountdownTiming.NextInterval(TimeSpan.Zero, false, false));
        Assert.Null(CountdownTiming.NextInterval(null, false, false));
    }

    [Fact]
    public void VisibleCountdownOrStatsRefreshEverySecond()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), CountdownTiming.NextInterval(TimeSpan.FromMinutes(5), true, false));
        Assert.Equal(TimeSpan.FromSeconds(1), CountdownTiming.NextInterval(null, true, true));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void VisibleViewsScheduleNearCountdownDeadline(bool showCountdown, bool showStats)
    {
        Assert.Equal(TimeSpan.FromSeconds(1),
            CountdownTiming.NextInterval(TimeSpan.FromMilliseconds(1750), showCountdown, showStats));
        Assert.Equal(TimeSpan.FromMilliseconds(250),
            CountdownTiming.NextInterval(TimeSpan.FromMilliseconds(250), showCountdown, showStats));
        Assert.Equal(TimeSpan.FromMilliseconds(1),
            CountdownTiming.NextInterval(TimeSpan.Zero, showCountdown, showStats));
    }

    [Fact]
    public void DelayedResumeRecalculatesRemainingFromMonotonicElapsedTime()
    {
        var start = 10 * Stopwatch.Frequency;
        var duration = TimeSpan.FromMinutes(1);

        Assert.Equal(TimeSpan.FromSeconds(45),
            CountdownTiming.Remaining(duration, start, start + 15 * Stopwatch.Frequency));
        Assert.True(CountdownTiming.Remaining(duration, start, start + 90 * Stopwatch.Frequency) < TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromMilliseconds(1),
            CountdownTiming.NextInterval(CountdownTiming.Remaining(duration, start, start + 90 * Stopwatch.Frequency), false, false));
    }

    [Fact]
    public void PausesPreserveRemainingTimeAcrossMultipleResumes()
    {
        var countdown = new CountdownTimer();
        var second = Stopwatch.Frequency;
        countdown.Start(TimeSpan.FromMinutes(1), 0);

        Assert.True(countdown.TryPause(15 * second));
        Assert.Equal(TimeSpan.FromSeconds(45), countdown.Remaining(100 * second));
        Assert.Null(countdown.NextInterval(100 * second, showCountdown: true, showStats: false));
        Assert.Equal(TimeSpan.FromSeconds(1),
            countdown.NextInterval(100 * second, showCountdown: false, showStats: true));
        Assert.True(countdown.TryResume(100 * second));
        Assert.Equal(TimeSpan.FromSeconds(45),
            countdown.NextInterval(100 * second, showCountdown: false, showStats: false));
        Assert.Equal(TimeSpan.FromSeconds(25), countdown.Remaining(120 * second));
        Assert.True(countdown.TryPause(120 * second));
        Assert.Equal(TimeSpan.FromSeconds(25), countdown.Remaining(500 * second));
        Assert.True(countdown.TryResume(500 * second));
        Assert.Equal(TimeSpan.FromSeconds(1), countdown.Remaining(524 * second));
        Assert.Equal(TimeSpan.Zero, countdown.Remaining(525 * second));
    }

    [Fact]
    public void ExpiredCountdownCannotBePausedBeforeCompletionIsHandled()
    {
        var countdown = new CountdownTimer();
        countdown.Start(TimeSpan.FromSeconds(1), 0);

        Assert.False(countdown.TryPause(Stopwatch.Frequency));
        Assert.Equal(CountdownState.Running, countdown.State);
        Assert.Equal(TimeSpan.Zero, countdown.Remaining(Stopwatch.Frequency));
    }

    [Fact]
    public void StoppingPausedCountdownPreventsResume()
    {
        var countdown = new CountdownTimer();
        countdown.Start(TimeSpan.FromMinutes(1), 0);
        Assert.True(countdown.TryPause(Stopwatch.Frequency));

        countdown.Stop();

        Assert.False(countdown.TryResume(2 * Stopwatch.Frequency));
        Assert.Throws<InvalidOperationException>(() => countdown.Remaining(2 * Stopwatch.Frequency));
        countdown.Start(TimeSpan.FromMinutes(2), 3 * Stopwatch.Frequency);
        Assert.Equal(TimeSpan.FromMinutes(2), countdown.Remaining(3 * Stopwatch.Frequency));
    }
}
