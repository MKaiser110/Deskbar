using System.Globalization;

namespace Deskbar.Services;

internal readonly record struct ICalendarEventDuration(int CalendarDays, TimeSpan ClockTime, bool HasTimePart)
{
    private const long MaxClockSeconds = long.MaxValue / TimeSpan.TicksPerSecond;

    public static ICalendarEventDuration Parse(ICalendarSourceProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!property.Name.Equals("DURATION", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("This iCalendar property is not an event duration.");
        }

        string? valueType = null;
        foreach (var (name, value, multiple) in ICalendarParameters.Read(property.Parameters))
        {
            if (name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
            {
                if (valueType is not null || multiple)
                {
                    throw new InvalidDataException("Invalid or duplicate iCalendar VALUE parameter.");
                }
                valueType = value;
            }
        }
        if (valueType is not null && !valueType.Equals("DURATION", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Unsupported iCalendar duration value type.");
        }

        var text = property.Value.AsSpan();
        var index = 0;
        if (index < text.Length && text[index] == '+')
        {
            index++;
        }
        if (index >= text.Length || text[index++] != 'P')
        {
            throw new InvalidDataException("An event duration must be positive and start with P.");
        }

        var days = 0;
        long seconds = 0;
        var hasTimePart = false;
        if (index < text.Length && text[index] != 'T')
        {
            var number = ReadNumber(text, ref index);
            if (index >= text.Length)
            {
                throw new InvalidDataException("An iCalendar duration is missing its unit.");
            }
            var unit = text[index++];
            if (unit == 'W' && index == text.Length && number <= int.MaxValue / 7)
            {
                days = (int)number * 7;
            }
            else if (unit == 'D' && number <= int.MaxValue)
            {
                days = (int)number;
            }
            else
            {
                throw new InvalidDataException("Invalid or excessive iCalendar calendar duration.");
            }
        }

        if (index < text.Length && text[index] == 'T')
        {
            hasTimePart = true;
            index++;
            var previousUnit = 0;
            while (index < text.Length)
            {
                var number = ReadNumber(text, ref index);
                if (index >= text.Length)
                {
                    throw new InvalidDataException("An iCalendar duration is missing its time unit.");
                }
                var unit = text[index++] switch
                {
                    'H' => 1,
                    'M' => 2,
                    'S' => 3,
                    _ => throw new InvalidDataException("Invalid iCalendar duration time unit.")
                };
                if (unit <= previousUnit || (previousUnit == 1 && unit == 3))
                {
                    throw new InvalidDataException("Invalid iCalendar duration time unit order.");
                }
                var multiplier = unit == 1 ? 3600 : unit == 2 ? 60 : 1;
                if (number > (MaxClockSeconds - seconds) / multiplier)
                {
                    throw new InvalidDataException("The iCalendar duration exceeds the supported time range.");
                }
                seconds += number * multiplier;
                previousUnit = unit;
            }
            if (previousUnit == 0)
            {
                throw new InvalidDataException("An iCalendar duration has an empty time part.");
            }
        }

        if (index != text.Length || (days == 0 && seconds == 0))
        {
            throw new InvalidDataException("Invalid or non-positive iCalendar event duration.");
        }
        return new ICalendarEventDuration(days, TimeSpan.FromTicks(seconds * TimeSpan.TicksPerSecond), hasTimePart);
    }

    private static long ReadNumber(ReadOnlySpan<char> text, ref int index)
    {
        var start = index;
        while (index < text.Length && text[index] is >= '0' and <= '9')
        {
            index++;
        }
        if (start == index ||
            !long.TryParse(text[start..index], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            throw new InvalidDataException("Invalid or excessive iCalendar duration number.");
        }
        return number;
    }
}
