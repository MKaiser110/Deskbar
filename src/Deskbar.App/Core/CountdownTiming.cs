using System.Diagnostics;

namespace Deskbar.Core;

public static class CountdownTiming
{
    public static bool TryParseDuration(string? minutesText, string? secondsText, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (!int.TryParse(minutesText, out var minutes) || minutes is < 0 or > 1440 ||
            !int.TryParse(secondsText, out var seconds) || seconds is < 0 or > 59 ||
            (minutes == 0 && seconds == 0) || (minutes == 1440 && seconds != 0))
        {
            return false;
        }

        duration = TimeSpan.FromSeconds(minutes * 60 + seconds);
        return true;
    }

    public static TimeSpan Remaining(TimeSpan duration, long startedAt, long timestamp) =>
        duration - Stopwatch.GetElapsedTime(startedAt, timestamp);

    public static string FormatRemaining(TimeSpan remaining)
    {
        var seconds = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    public static TimeSpan? NextInterval(TimeSpan? remaining, bool showCountdown, bool showStats)
    {
        if (remaining is { } time)
        {
            var deadline = time > TimeSpan.FromMilliseconds(1) ? time : TimeSpan.FromMilliseconds(1);
            return (showStats || showCountdown) && deadline > TimeSpan.FromSeconds(1)
                ? TimeSpan.FromSeconds(1)
                : deadline;
        }

        return showStats ? TimeSpan.FromSeconds(1) : null;
    }
}
