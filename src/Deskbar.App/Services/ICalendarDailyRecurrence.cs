using System.Globalization;

namespace Deskbar.Services;

internal readonly record struct ICalendarDailyRecurrence(int Interval, int? Count, DateOnly? Until)
{
    public static ICalendarDailyRecurrence Parse(ICalendarSourceProperty property)
    {
        if (property.Value.Length > 256)
        {
            throw new InvalidDataException("The iCalendar recurrence rule exceeds the supported size.");
        }
        string? valueType = null;
        foreach (var (name, value, multiple) in ICalendarParameters.Read(property.Parameters))
        {
            if (!name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("This recurrence rule has unsupported parameters.");
            }
            if (valueType is not null || multiple || !value.Equals("RECUR", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Invalid iCalendar recurrence VALUE parameter.");
            }
            valueType = value;
        }

        string? frequency = null;
        int? interval = null;
        int? count = null;
        DateOnly? until = null;
        foreach (var part in property.Value.Split(';'))
        {
            var equals = part.IndexOf('=');
            if (equals <= 0 || equals == part.Length - 1 || part.IndexOf('=', equals + 1) >= 0)
            {
                throw new InvalidDataException("An iCalendar recurrence rule is malformed.");
            }
            var name = part[..equals];
            var value = part[(equals + 1)..];
            if (name.Equals("FREQ", StringComparison.OrdinalIgnoreCase))
            {
                if (frequency is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate FREQ.");
                }
                frequency = value;
            }
            else if (name.Equals("INTERVAL", StringComparison.OrdinalIgnoreCase))
            {
                if (interval is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate INTERVAL.");
                }
                interval = PositiveInteger(value);
            }
            else if (name.Equals("COUNT", StringComparison.OrdinalIgnoreCase))
            {
                if (count is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate COUNT.");
                }
                count = PositiveInteger(value);
            }
            else if (name.Equals("UNTIL", StringComparison.OrdinalIgnoreCase))
            {
                if (until is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate UNTIL.");
                }
                if (!DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var end))
                {
                    throw new InvalidDataException("An all-day recurrence UNTIL must be a valid DATE.");
                }
                until = end;
            }
            else
            {
                throw new NotSupportedException("This iCalendar recurrence rule is not supported.");
            }
        }
        if (frequency is null)
        {
            throw new InvalidDataException("An iCalendar recurrence rule is missing FREQ.");
        }
        if (!frequency.Equals("DAILY", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("Only daily all-day recurrence is supported.");
        }
        if (count is not null && until is not null)
        {
            throw new InvalidDataException("An iCalendar recurrence cannot use both COUNT and UNTIL.");
        }
        return new ICalendarDailyRecurrence(interval ?? 1, count, until);
    }

    public IReadOnlyList<ICalendarEventBaseInterval> OnDay(
        ICalendarEventBaseInterval baseInterval, DateOnly day, int limit, CancellationToken cancellationToken)
    {
        if (baseInterval.Kind != ICalendarDateTimeKind.Date)
        {
            throw new NotSupportedException("Only daily all-day recurrence is supported.");
        }
        var startDay = DateOnly.FromDateTime(baseInterval.Start);
        if (Until is { } until && until < startDay)
        {
            throw new InvalidDataException("An iCalendar recurrence UNTIL precedes DTSTART.");
        }
        var daysSinceStart = day.DayNumber - startDay.DayNumber;
        if (daysSinceStart < 0)
        {
            return [];
        }
        var duration = (int)(baseInterval.EndExclusive - baseInterval.Start).TotalDays;
        var first = daysSinceStart < duration ? 0 : (daysSinceStart - duration) / Interval + 1;
        var last = daysSinceStart / Interval;
        if (Count is { } count)
        {
            last = Math.Min(last, count - 1);
        }
        if (Until is { } endDate)
        {
            last = Math.Min(last, (endDate.DayNumber - startDay.DayNumber) / Interval);
        }
        if (last < first)
        {
            return [];
        }
        var number = last - first + 1;
        if (number > limit)
        {
            throw new InvalidDataException("The selected day contains too many events.");
        }

        var result = new List<ICalendarEventBaseInterval>(number);
        for (var index = first; index <= last; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offsetDays = index * Interval;
            try
            {
                result.Add(baseInterval with
                {
                    Start = baseInterval.Start.AddDays(offsetDays),
                    EndExclusive = baseInterval.EndExclusive.AddDays(offsetDays)
                });
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException("An iCalendar recurrence exceeds the supported date range.", exception);
            }
        }
        return result;
    }

    private static int PositiveInteger(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            throw new InvalidDataException("An iCalendar recurrence requires positive bounded integers.");
        }
        return number;
    }
}
