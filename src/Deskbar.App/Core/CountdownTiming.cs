using System.Diagnostics;

namespace Deskbar.Core;

public static class CountdownTiming
{
    public static TimeSpan Remaining(TimeSpan duration, long startedAt, long timestamp) =>
        duration - Stopwatch.GetElapsedTime(startedAt, timestamp);

    public static string FormatRemaining(TimeSpan remaining)
    {
        var seconds = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    public static TimeSpan? NextInterval(TimeSpan? remaining, bool showCountdown, bool showStats)
    {
        if (showStats || (remaining is not null && showCountdown))
        {
            return TimeSpan.FromSeconds(1);
        }

        if (remaining is { } time)
        {
            return time > TimeSpan.FromMilliseconds(1) ? time : TimeSpan.FromMilliseconds(1);
        }

        return null;
    }
}
