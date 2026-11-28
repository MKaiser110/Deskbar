using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalendarServiceTests
{
    [Fact]
    public void FormatsTheLocalCalendarDate()
    {
        var date = new DateTime(2026, 11, 28, 12, 0, 0);
        var formatted = CalendarService.FormatDate(date);

        Assert.Contains("28.", formatted);
        Assert.Contains("2026", formatted);
    }
}
