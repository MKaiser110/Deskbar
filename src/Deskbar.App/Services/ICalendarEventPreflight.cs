using System.Globalization;
using System.Text;

namespace Deskbar.Services;

// This only checks component boundaries and event identity, not complete iCalendar validity.
internal static class ICalendarEventPreflight
{
    private const int MaxCharacters = 8 * 1024 * 1024;
    private const int MaxComponentDepth = 64;

    public static void Validate(string calendarData)
    {
        ArgumentNullException.ThrowIfNull(calendarData);
        if (calendarData.Length > MaxCharacters)
        {
            throw new InvalidDataException("The iCalendar data exceeds the size limit.");
        }

        var components = new Stack<string>();
        var sawCalendar = false;
        var finishedCalendar = false;
        var sawUid = false;
        var sawTimestamp = false;
        foreach (var line in Unfold(calendarData))
        {
            var (name, value, parameters) = ReadContentLine(line);
            if (name.Equals("BEGIN", StringComparison.OrdinalIgnoreCase))
            {
                if (parameters is not null || !IsToken(value) || components.Count >= MaxComponentDepth ||
                    (components.Count == 0 && (sawCalendar || !value.Equals("VCALENDAR", StringComparison.OrdinalIgnoreCase))) ||
                    (components.Count != 0 && value.Equals("VCALENDAR", StringComparison.OrdinalIgnoreCase)) ||
                    (value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase) && components.Count != 1))
                {
                    throw new InvalidDataException("Invalid iCalendar component start.");
                }

                if (components.Count == 0)
                {
                    sawCalendar = true;
                }
                if (value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    sawUid = false;
                    sawTimestamp = false;
                }
                components.Push(value);
            }
            else if (name.Equals("END", StringComparison.OrdinalIgnoreCase))
            {
                if (parameters is not null || components.Count == 0 ||
                    !components.Peek().Equals(value, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Invalid iCalendar component end.");
                }
                if (components.Count == 2 && components.Peek().Equals("VEVENT", StringComparison.OrdinalIgnoreCase) &&
                    (!sawUid || !sawTimestamp))
                {
                    throw new InvalidDataException("An iCalendar event is missing its original UID or DTSTAMP.");
                }
                components.Pop();
                if (components.Count == 0)
                {
                    finishedCalendar = true;
                }
            }
            else
            {
                if (components.Count == 0)
                {
                    throw new InvalidDataException("An iCalendar property is outside the calendar.");
                }
                if (components.Count != 2 || !components.Peek().Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (name.Equals("UID", StringComparison.OrdinalIgnoreCase))
                {
                    if (sawUid || string.IsNullOrWhiteSpace(value))
                    {
                        throw new InvalidDataException("An iCalendar event has an invalid or duplicate UID.");
                    }
                    sawUid = true;
                }
                else if (name.Equals("DTSTAMP", StringComparison.OrdinalIgnoreCase))
                {
                    if (sawTimestamp ||
                        !DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out _))
                    {
                        throw new InvalidDataException("An iCalendar event has an invalid or duplicate UTC DTSTAMP.");
                    }
                    sawTimestamp = true;
                }
            }
        }
        if (!sawCalendar || !finishedCalendar || components.Count != 0)
        {
            throw new InvalidDataException("The iCalendar component is incomplete.");
        }
    }

    internal static IEnumerable<string> Unfold(string data)
    {
        var logicalLine = new StringBuilder();
        var position = 0;
        while (position < data.Length)
        {
            var start = position;
            while (position < data.Length && data[position] is not '\r' and not '\n')
            {
                position++;
            }
            var length = position - start;
            if (position < data.Length && data[position++] == '\r' &&
                (position >= data.Length || data[position++] != '\n'))
            {
                throw new InvalidDataException("An iCalendar line has an invalid line ending.");
            }
            if (length == 0)
            {
                throw new InvalidDataException("An iCalendar content line is empty.");
            }
            if (data[start] is ' ' or '\t')
            {
                if (logicalLine.Length == 0)
                {
                    throw new InvalidDataException("An iCalendar continuation has no preceding line.");
                }
                logicalLine.Append(data, start + 1, length - 1);
            }
            else
            {
                if (logicalLine.Length != 0)
                {
                    yield return logicalLine.ToString();
                    logicalLine.Clear();
                }
                logicalLine.Append(data, start, length);
            }
        }
        if (logicalLine.Length != 0)
        {
            yield return logicalLine.ToString();
        }
    }

    internal static (string Name, string Value, string? Parameters) ReadContentLine(string line)
    {
        var quoted = false;
        var delimiter = -1;
        for (var index = 0; index < line.Length; index++)
        {
            if (line[index] == '"')
            {
                quoted = !quoted;
            }
            else if (line[index] == ':' && !quoted)
            {
                delimiter = index;
                break;
            }
        }
        if (delimiter < 0)
        {
            throw new InvalidDataException("An iCalendar content line has no value delimiter.");
        }
        var parameterStart = line.IndexOf(';', 0, delimiter);
        var name = line[..(parameterStart < 0 ? delimiter : parameterStart)];
        if (!IsToken(name))
        {
            throw new InvalidDataException("An iCalendar content line has an invalid name.");
        }
        if (parameterStart >= 0)
        {
            ValidateParameters(line.AsSpan(parameterStart, delimiter - parameterStart));
        }
        var parameters = parameterStart < 0 ? null : line[parameterStart..delimiter];
        return (name, line[(delimiter + 1)..], parameters);
    }

    internal static void ValidateParameters(ReadOnlySpan<char> parameters)
    {
        var index = 0;
        while (index < parameters.Length)
        {
            if (parameters[index++] != ';')
            {
                throw new InvalidDataException("Invalid iCalendar parameter separator.");
            }
            var nameStart = index;
            while (index < parameters.Length && parameters[index] != '=')
            {
                index++;
            }
            if (index == parameters.Length || !IsToken(parameters[nameStart..index].ToString()))
            {
                throw new InvalidDataException("Invalid iCalendar parameter name.");
            }
            index++;
            do
            {
                var quoted = index < parameters.Length && parameters[index] == '"';
                if (quoted)
                {
                    index++;
                }
                while (index < parameters.Length)
                {
                    var character = parameters[index];
                    if (quoted ? character == '"' : character is ';' or ',')
                    {
                        break;
                    }
                    if ((character < ' ' && character != '\t') || character == '\u007f' ||
                        (!quoted && character is '"' or ':'))
                    {
                        throw new InvalidDataException("Invalid iCalendar parameter value.");
                    }
                    index++;
                }
                if (quoted && (index == parameters.Length || parameters[index++] != '"'))
                {
                    throw new InvalidDataException("Unterminated iCalendar parameter value.");
                }
                if (index == parameters.Length || parameters[index] != ',')
                {
                    break;
                }
                index++;
            }
            while (true);
        }
    }

    private static bool IsToken(string value) =>
        value.Length != 0 && value.All(character =>
            character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
