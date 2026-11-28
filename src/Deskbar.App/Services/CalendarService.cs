using Windows.System;

namespace Deskbar.Services;

public sealed class CalendarService
{
    public static string FormatDate(DateTime date) =>
        date.ToString("dddd, d. MMMM yyyy");

    public static string FormatSelectedDate(DateTimeOffset? date) =>
        date is { } selected ? $"Ausgewählt: {FormatDate(selected.Date)}" : "Kein Datum ausgewählt.";

    public static async Task<bool> OpenCalendarAsync()
    {
        return await Launcher.LaunchUriAsync(new Uri("ms-calendar:"));
    }
}
