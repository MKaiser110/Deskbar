namespace Deskbar.Core;

public static class WidgetRefreshSchedule
{
    public static TimeSpan? NextInterval(DateTime now, bool clockEnabled, bool metricsEnabled)
    {
        if (metricsEnabled)
        {
            return TimeSpan.FromSeconds(2);
        }

        if (!clockEnabled)
        {
            return null;
        }

        var ticksUntilNextMinute = TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute;
        return TimeSpan.FromTicks(Math.Max(ticksUntilNextMinute, TimeSpan.TicksPerMillisecond));
    }
}
