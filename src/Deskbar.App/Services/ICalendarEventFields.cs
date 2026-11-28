using System.Globalization;

namespace Deskbar.Services;

internal sealed record ICalendarEventFields(
    ICalendarEventSource Source,
    ICalendarSourceProperty Uid,
    string UidText,
    DateTime TimestampUtc,
    ICalendarSourceProperty? Summary,
    string? SummaryText,
    ICalendarSourceProperty? Location,
    string? LocationText,
    ICalendarDateTimeValue? Start,
    ICalendarDateTimeValue? End,
    ICalendarDateTimeValue? RecurrenceId,
    ICalendarEventDuration? Duration)
{
    public static ICalendarEventFields Read(ICalendarEventSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ICalendarSourceProperty? uid = null;
        ICalendarSourceProperty? timestamp = null;
        ICalendarSourceProperty? summary = null;
        ICalendarSourceProperty? location = null;
        ICalendarSourceProperty? start = null;
        ICalendarSourceProperty? end = null;
        ICalendarSourceProperty? recurrenceId = null;
        ICalendarSourceProperty? duration = null;

        foreach (var property in source.Properties)
        {
            if (property.Name.Equals("UID", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref uid, property);
            }
            else if (property.Name.Equals("DTSTAMP", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref timestamp, property);
            }
            else if (property.Name.Equals("SUMMARY", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref summary, property);
            }
            else if (property.Name.Equals("LOCATION", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref location, property);
            }
            else if (property.Name.Equals("DTSTART", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref start, property);
            }
            else if (property.Name.Equals("DTEND", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref end, property);
            }
            else if (property.Name.Equals("RECURRENCE-ID", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref recurrenceId, property);
            }
            else if (property.Name.Equals("DURATION", StringComparison.OrdinalIgnoreCase))
            {
                AssignOnce(ref duration, property);
            }
        }

        if (uid is null || string.IsNullOrWhiteSpace(uid.Value) || timestamp is null ||
            !DateTime.TryParseExact(timestamp.Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestampUtc))
        {
            throw new InvalidDataException("An iCalendar event has an invalid UID or UTC DTSTAMP.");
        }

        var uidText = ICalendarTextValue.Parse(uid);
        if (string.IsNullOrWhiteSpace(uidText))
        {
            throw new InvalidDataException("An iCalendar event has an empty decoded UID.");
        }

        if (duration is not null && end is not null)
        {
            throw new InvalidDataException("An iCalendar event cannot have both DURATION and DTEND.");
        }
        var startValue = start is null ? (ICalendarDateTimeValue?)null : ICalendarDateTimeValue.Parse(start);
        var durationValue = duration is null ? (ICalendarEventDuration?)null : ICalendarEventDuration.Parse(duration);
        if (startValue?.Kind == ICalendarDateTimeKind.Date && durationValue?.HasTimePart == true)
        {
            throw new InvalidDataException("An all-day iCalendar event duration must use days or weeks.");
        }

        return new ICalendarEventFields(
            source, uid, uidText, timestampUtc, summary, summary is null ? null : ICalendarTextValue.Parse(summary),
            location, location is null ? null : ICalendarTextValue.Parse(location),
            startValue,
            end is null ? null : ICalendarDateTimeValue.Parse(end),
            recurrenceId is null ? null : ICalendarDateTimeValue.Parse(recurrenceId),
            durationValue);
    }

    private static void AssignOnce(ref ICalendarSourceProperty? target, ICalendarSourceProperty property)
    {
        if (target is not null)
        {
            throw new InvalidDataException($"An iCalendar event has a duplicate {property.Name} property.");
        }
        target = property;
    }
}
