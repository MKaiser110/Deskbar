namespace Deskbar.Services;

internal sealed record ICalendarEventBaseInterval(
    ICalendarEventFields Fields,
    ICalendarDateTimeKind Kind,
    DateTime Start,
    DateTime EndExclusive)
{
    public bool IsInstant => Start == EndExclusive;

    public static ICalendarEventBaseInterval Create(ICalendarEventFields fields, TimeZoneInfo? floatingTimeZone = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var start = fields.Start
            ?? throw new InvalidOperationException("An iCalendar base interval requires DTSTART.");
        var startValue = Resolve(start, floatingTimeZone);

        DateTime end;
        if (fields.End is { } explicitEnd)
        {
            if ((start.Kind == ICalendarDateTimeKind.Date) != (explicitEnd.Kind == ICalendarDateTimeKind.Date))
            {
                throw new InvalidDataException("An iCalendar event's DTSTART and DTEND value types do not match.");
            }
            end = Resolve(explicitEnd, floatingTimeZone);
            if (end <= startValue)
            {
                throw new InvalidDataException("An iCalendar event's DTEND must be after DTSTART.");
            }
        }
        else
        {
            try
            {
                if (fields.Duration is { } duration)
                {
                    var nominalEnd = start with { Value = start.Value.AddDays(duration.CalendarDays) };
                    end = Resolve(nominalEnd, floatingTimeZone).Add(duration.ClockTime);
                }
                else
                {
                    end = start.Kind == ICalendarDateTimeKind.Date ? startValue.AddDays(1) : startValue;
                }
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException("The iCalendar event end is outside the supported date range.", exception);
            }
        }

        var kind = start.Kind == ICalendarDateTimeKind.Date ? ICalendarDateTimeKind.Date : ICalendarDateTimeKind.Utc;
        return new ICalendarEventBaseInterval(fields, kind, startValue, end);
    }

    private static DateTime Resolve(ICalendarDateTimeValue value, TimeZoneInfo? floatingTimeZone)
    {
        if (value.Kind is ICalendarDateTimeKind.Date or ICalendarDateTimeKind.Utc)
        {
            return value.Value;
        }
        if (value.Kind != ICalendarDateTimeKind.Floating || floatingTimeZone is null)
        {
            throw new NotSupportedException("This event time requires an available time-zone definition.");
        }
        if (floatingTimeZone.IsInvalidTime(value.Value))
        {
            throw new NotSupportedException("The selected time zone skips a floating event time.");
        }

        var offset = floatingTimeZone.IsAmbiguousTime(value.Value)
            ? floatingTimeZone.GetAmbiguousTimeOffsets(value.Value).Max()
            : floatingTimeZone.GetUtcOffset(value.Value);
        try
        {
            return new DateTimeOffset(value.Value, offset).UtcDateTime;
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException("The floating event time is outside the supported UTC range.", exception);
        }
    }
}
