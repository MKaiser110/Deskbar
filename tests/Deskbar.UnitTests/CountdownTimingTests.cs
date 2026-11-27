using Deskbar.Core;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CountdownTimingTests
{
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
}
