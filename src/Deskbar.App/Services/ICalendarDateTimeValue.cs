using System.Globalization;

namespace Deskbar.Services;

internal enum ICalendarDateTimeKind
{
    Date,
    Utc,
    Floating,
    Zoned
}

internal readonly record struct ICalendarDateTimeValue(
    ICalendarDateTimeKind Kind,
    DateTime Value,
    string? TimeZoneId)
{
    public static ICalendarDateTimeValue Parse(ICalendarSourceProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!property.Name.Equals("DTSTART", StringComparison.OrdinalIgnoreCase) &&
            !property.Name.Equals("DTEND", StringComparison.OrdinalIgnoreCase) &&
            !property.Name.Equals("RECURRENCE-ID", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("This iCalendar property is not a supported single date or date-time.");
        }

        string? valueType = null;
        string? timeZoneId = null;
        foreach (var (name, value, multipleValues) in ICalendarParameters.Read(property.Parameters))
        {
            if (name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
            {
                if (valueType is not null || multipleValues)
                {
                    throw new InvalidDataException("Invalid or duplicate iCalendar VALUE parameter.");
                }
                valueType = value;
            }
            else if (name.Equals("TZID", StringComparison.OrdinalIgnoreCase))
            {
                if (timeZoneId is not null || multipleValues)
                {
                    throw new InvalidDataException("Invalid or duplicate iCalendar TZID parameter.");
                }
                timeZoneId = value;
                if (timeZoneId.Length == 0)
                {
                    throw new InvalidDataException("An iCalendar TZID cannot be empty.");
                }
            }
        }

        var isDate = valueType?.Equals("DATE", StringComparison.OrdinalIgnoreCase) == true;
        if (valueType is not null && !isDate &&
            !valueType.Equals("DATE-TIME", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Unsupported iCalendar date value type.");
        }

        var isUtc = !isDate && property.Value.EndsWith('Z');
        var format = isDate ? "yyyyMMdd" : isUtc ? "yyyyMMdd'T'HHmmss'Z'" : "yyyyMMdd'T'HHmmss";
        if (!DateTime.TryParseExact(property.Value, format, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var valueDateTime) ||
            (timeZoneId is not null && (isDate || isUtc)))
        {
            throw new InvalidDataException("Invalid iCalendar date or date-time value.");
        }

        var kind = isDate ? ICalendarDateTimeKind.Date :
            isUtc ? ICalendarDateTimeKind.Utc :
            timeZoneId is null ? ICalendarDateTimeKind.Floating : ICalendarDateTimeKind.Zoned;
        return new ICalendarDateTimeValue(kind,
            DateTime.SpecifyKind(valueDateTime, isUtc ? DateTimeKind.Utc : DateTimeKind.Unspecified), timeZoneId);
    }
}
