namespace Deskbar.Services;

internal readonly record struct CalendarMonthRange(
    DateTimeOffset VisibleStartUtc,
    DateTimeOffset VisibleEndUtc,
    DateTimeOffset QueryStartUtc,
    DateTimeOffset QueryEndUtc)
{
    private static readonly TimeSpan QueryPadding = TimeSpan.FromDays(2);

    public static CalendarMonthRange Create(DateOnly dateInMonth, TimeZoneInfo displayTimeZone)
    {
        ArgumentNullException.ThrowIfNull(displayTimeZone);
        var localStart = new DateTime(dateInMonth.Year, dateInMonth.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var localEnd = localStart.AddMonths(1);
        var start = ToUtc(localStart, displayTimeZone);
        var end = ToUtc(localEnd, displayTimeZone);
        if (end <= start)
        {
            throw new InvalidOperationException("The selected time zone produces an invalid month range.");
        }

        return new CalendarMonthRange(start, end, start.Subtract(QueryPadding), end.Add(QueryPadding));
    }

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo timeZone)
    {
        if (timeZone.IsInvalidTime(local))
        {
            throw new InvalidOperationException("The selected time zone skips a month boundary.");
        }

        if (timeZone.IsAmbiguousTime(local))
        {
            var earliestOffset = timeZone.GetAmbiguousTimeOffsets(local).Max();
            return new DateTimeOffset(local, earliestOffset).ToUniversalTime();
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, timeZone));
    }
}
