namespace Deskbar.Services;

internal sealed record ICalendarSourceProperty(string Name, string? Parameters, string Value);

internal sealed record ICalendarEventSource(IReadOnlyList<ICalendarSourceProperty> Properties);

internal static class ICalendarEventSourceReader
{
    private const int MaxEvents = 10_000;
    private const int MaxEventProperties = 100_000;

    public static IReadOnlyList<ICalendarEventSource> Read(string calendarData)
    {
        ICalendarEventPreflight.Validate(calendarData);
        var events = new List<ICalendarEventSource>();
        List<ICalendarSourceProperty>? properties = null;
        var depth = 0;
        var propertyCount = 0;
        foreach (var line in ICalendarEventPreflight.Unfold(calendarData))
        {
            var (name, value, parameters) = ICalendarEventPreflight.ReadContentLine(line);
            if (name.Equals("BEGIN", StringComparison.OrdinalIgnoreCase))
            {
                depth++;
                if (depth == 2 && value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (events.Count == MaxEvents)
                    {
                        throw new InvalidDataException("The iCalendar data contains too many events.");
                    }
                    properties = [];
                }
            }
            else if (name.Equals("END", StringComparison.OrdinalIgnoreCase))
            {
                if (depth == 2 && properties is not null)
                {
                    events.Add(new ICalendarEventSource(properties));
                    properties = null;
                }
                depth--;
            }
            else if (depth == 2 && properties is not null)
            {
                if (++propertyCount > MaxEventProperties)
                {
                    throw new InvalidDataException("The iCalendar data contains too many event properties.");
                }
                properties.Add(new ICalendarSourceProperty(name, parameters, value));
            }
        }
        return events;
    }
}
