using System.Globalization;

namespace Deskbar.Services;

internal sealed record ICalendarEventFields(
    ICalendarEventSource Source,
    ICalendarSourceProperty Uid,
    string UidText,
    DateTime TimestampUtc,
    ICalendarSourceProperty? Summary,
    string? SummaryText,
    ICalendarDateTimeValue? Start,
    ICalendarDateTimeValue? End,
    ICalendarDateTimeValue? RecurrenceId)
{
    public static ICalendarEventFields Read(ICalendarEventSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ICalendarSourceProperty? uid = null;
        ICalendarSourceProperty? timestamp = null;
        ICalendarSourceProperty? summary = null;
        ICalendarSourceProperty? start = null;
        ICalendarSourceProperty? end = null;
        ICalendarSourceProperty? recurrenceId = null;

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

        return new ICalendarEventFields(
            source, uid, uidText, timestampUtc, summary, summary is null ? null : ICalendarTextValue.Parse(summary),
            start is null ? null : ICalendarDateTimeValue.Parse(start),
            end is null ? null : ICalendarDateTimeValue.Parse(end),
            recurrenceId is null ? null : ICalendarDateTimeValue.Parse(recurrenceId));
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
