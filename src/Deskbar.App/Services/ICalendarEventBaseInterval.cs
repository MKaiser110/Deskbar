namespace Deskbar.Services;

internal sealed record ICalendarEventBaseInterval(
    ICalendarEventFields Fields,
    ICalendarDateTimeKind Kind,
    DateTime Start,
    DateTime EndExclusive)
{
    public bool IsInstant => Start == EndExclusive;

    public static ICalendarEventBaseInterval Create(ICalendarEventFields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var start = fields.Start
            ?? throw new InvalidOperationException("An iCalendar base interval requires DTSTART.");
        EnsureSupported(start.Kind);

        DateTime end;
        if (fields.End is { } explicitEnd)
        {
            if ((start.Kind == ICalendarDateTimeKind.Date) != (explicitEnd.Kind == ICalendarDateTimeKind.Date))
            {
                throw new InvalidDataException("An iCalendar event's DTSTART and DTEND value types do not match.");
            }
            EnsureSupported(explicitEnd.Kind);
            if (explicitEnd.Value <= start.Value)
            {
                throw new InvalidDataException("An iCalendar event's DTEND must be after DTSTART.");
            }
            end = explicitEnd.Value;
        }
        else
        {
            try
            {
                if (fields.Duration is { } duration)
                {
                    end = start.Value.AddDays(duration.CalendarDays).Add(duration.ClockTime);
                }
                else
                {
                    end = start.Kind == ICalendarDateTimeKind.Date ? start.Value.AddDays(1) : start.Value;
                }
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException("The iCalendar event end is outside the supported date range.", exception);
            }
        }

        return new ICalendarEventBaseInterval(fields, start.Kind, start.Value, end);
    }

    private static void EnsureSupported(ICalendarDateTimeKind kind)
    {
        if (kind is not (ICalendarDateTimeKind.Date or ICalendarDateTimeKind.Utc))
        {
            throw new NotSupportedException("Floating and TZID-based event times require time-zone resolution.");
        }
    }
}
