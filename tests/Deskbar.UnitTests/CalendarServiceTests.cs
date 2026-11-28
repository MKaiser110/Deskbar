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

    [Fact]
    public void SelectedDateUsesItsCalendarDayRatherThanConvertingToUtc()
    {
        var selected = new DateTimeOffset(2024, 2, 29, 0, 30, 0, TimeSpan.FromHours(14));

        var formatted = CalendarService.FormatSelectedDate(selected);

        Assert.StartsWith("Ausgewählt:", formatted);
        Assert.Contains("29.", formatted);
        Assert.Contains("2024", formatted);
    }

    [Fact]
    public void ClearingSelectionIsReportedExplicitly()
    {
        Assert.Equal("Kein Datum ausgewählt.", CalendarService.FormatSelectedDate(null));
    }
}
