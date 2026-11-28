using System.Globalization;
using System.Text;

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
        if (property.Parameters is { } parameters)
        {
            ICalendarEventPreflight.ValidateParameters(parameters);
            var index = 0;
            while (index < parameters.Length)
            {
                var nameStart = ++index;
                var equals = parameters.IndexOf('=', nameStart);
                var name = parameters[nameStart..equals];
                index = equals + 1;
                var valueStart = index;
                var quoted = index < parameters.Length && parameters[index] == '"';
                if (quoted)
                {
                    index = parameters.IndexOf('"', index + 1) + 1;
                }
                else
                {
                    while (index < parameters.Length && parameters[index] is not ';' and not ',')
                    {
                        index++;
                    }
                }

                var value = parameters[valueStart..index];
                var multipleValues = index < parameters.Length && parameters[index] == ',';
                while (index < parameters.Length && parameters[index] != ';')
                {
                    if (parameters[index] == '"')
                    {
                        index = parameters.IndexOf('"', index + 1) + 1;
                    }
                    else
                    {
                        index++;
                    }
                }

                if (name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
                {
                    if (valueType is not null || multipleValues)
                    {
                        throw new InvalidDataException("Invalid or duplicate iCalendar VALUE parameter.");
                    }
                    valueType = DecodeParameter(value, quoted);
                }
                else if (name.Equals("TZID", StringComparison.OrdinalIgnoreCase))
                {
                    if (timeZoneId is not null || multipleValues)
                    {
                        throw new InvalidDataException("Invalid or duplicate iCalendar TZID parameter.");
                    }
                    timeZoneId = DecodeParameter(value, quoted);
                    if (timeZoneId.Length == 0)
                    {
                        throw new InvalidDataException("An iCalendar TZID cannot be empty.");
                    }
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

    private static string DecodeParameter(string value, bool quoted)
    {
        var text = quoted ? value[1..^1] : value;
        var result = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '^' && index + 1 < text.Length)
            {
                var decoded = text[index + 1] switch
                {
                    '^' => '^',
                    '\'' => '"',
                    'n' or 'N' => '\n',
                    _ => '\0'
                };
                if (decoded != '\0')
                {
                    result.Append(decoded);
                    index++;
                    continue;
                }
            }
            result.Append(text[index]);
        }
        return result.ToString();
    }
}
