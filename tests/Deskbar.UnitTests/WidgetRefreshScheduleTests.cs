using Deskbar.Core;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class WidgetRefreshScheduleTests
{
    [Fact]
    public void ClockOnlySchedulesTheNextMinuteBoundary()
    {
        var time = new DateTime(2026, 11, 27, 23, 59, 45, 250);

        Assert.Equal(TimeSpan.FromMilliseconds(14750), WidgetRefreshSchedule.NextInterval(time, true, false));
        Assert.Equal(TimeSpan.FromMinutes(1), WidgetRefreshSchedule.NextInterval(time.Date, true, false));
        Assert.Equal(TimeSpan.FromMilliseconds(1),
            WidgetRefreshSchedule.NextInterval(time.Date.AddMinutes(1).AddTicks(-1), true, false));
    }

    [Fact]
    public void MetricsUseTwoSecondSamplingAndOtherWidgetsNeedNoTimer()
    {
        var time = new DateTime(2026, 11, 27, 12, 0, 0);

        Assert.Equal(TimeSpan.FromSeconds(2), WidgetRefreshSchedule.NextInterval(time, false, true));
        Assert.Equal(TimeSpan.FromSeconds(2), WidgetRefreshSchedule.NextInterval(time, true, true));
        Assert.Null(WidgetRefreshSchedule.NextInterval(time, false, false));
    }
}
