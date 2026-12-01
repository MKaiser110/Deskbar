using System.Globalization;

namespace Deskbar.Services;

internal readonly record struct ICalendarDateRecurrence(long StepDays, int? Count, DateOnly? Until)
{
    private const int MaxDatesPerType = 10_000;

    public static ICalendarDateRecurrence Parse(ICalendarSourceProperty property)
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
        var daysPerStep = frequency.Equals("DAILY", StringComparison.OrdinalIgnoreCase) ? 1 :
            frequency.Equals("WEEKLY", StringComparison.OrdinalIgnoreCase) ? 7 : 0;
        if (daysPerStep == 0)
        {
            throw new NotSupportedException("Only daily and weekly all-day recurrence is supported.");
        }
        if (count is not null && until is not null)
        {
            throw new InvalidDataException("An iCalendar recurrence cannot use both COUNT and UNTIL.");
        }
        return new ICalendarDateRecurrence((long)(interval ?? 1) * daysPerStep, count, until);
    }

    public static IReadOnlySet<DateOnly> ReadDates(
        ICalendarEventFields fields, string propertyName, CancellationToken cancellationToken)
    {
        var dates = new HashSet<DateOnly>();
        var valuesSeen = 0;
        foreach (var property in fields.Source.Properties)
        {
            if (!property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            cancellationToken.ThrowIfCancellationRequested();
            string? valueType = null;
            foreach (var (name, value, multiple) in ICalendarParameters.Read(property.Parameters))
            {
                if (!name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
                {
                    throw new NotSupportedException($"This {propertyName} has unsupported parameters.");
                }
                if (valueType is not null || multiple || !value.Equals("DATE", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Invalid all-day {propertyName} VALUE parameter.");
                }
                valueType = value;
            }
            if (valueType is null || property.Value.Length > MaxDatesPerType * 9 - 1)
            {
                throw new InvalidDataException($"The all-day {propertyName} value is missing its DATE type or exceeds its size limit.");
            }
            foreach (var value in property.Value.Split(','))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++valuesSeen > MaxDatesPerType ||
                    !DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                {
                    throw new InvalidDataException($"An all-day {propertyName} is invalid or exceeds the supported count.");
                }
                dates.Add(date);
            }
        }
        return dates;
    }

    public IReadOnlyList<ICalendarEventBaseInterval> OnDay(
        ICalendarEventBaseInterval baseInterval, DateOnly day, int limit, CancellationToken cancellationToken,
        IReadOnlySet<DateOnly>? exceptionDates = null, IReadOnlySet<DateOnly>? additionalDates = null)
    {
        if (baseInterval.Kind != ICalendarDateTimeKind.Date)
        {
            throw new NotSupportedException("Only daily and weekly all-day recurrence is supported.");
        }
        var startDay = DateOnly.FromDateTime(baseInterval.Start);
        if (Until is { } until && until < startDay)
        {
            throw new InvalidDataException("An iCalendar recurrence UNTIL precedes DTSTART.");
        }
        var duration = (int)(baseInterval.EndExclusive - baseInterval.Start).TotalDays;
        var result = new List<ICalendarEventBaseInterval>();
        var includedStarts = new HashSet<DateOnly>();
        var daysSinceStart = day.DayNumber - startDay.DayNumber;
        if (daysSinceStart >= 0)
        {
            var first = daysSinceStart < duration ? 0 : (daysSinceStart - duration) / StepDays + 1;
            var last = daysSinceStart / StepDays;
            if (Count is { } count)
            {
                last = Math.Min(last, count - 1);
            }
            if (Until is { } endDate)
            {
                last = Math.Min(last, (endDate.DayNumber - startDay.DayNumber) / StepDays);
            }
            if (last >= first)
            {
                if (last - first + 1 > limit + (exceptionDates?.Count ?? 0))
                {
                    throw new InvalidDataException("The selected day contains too many events.");
                }
                for (var index = first; index <= last; index++)
                {
                    AddOccurrence(DateOnly.FromDayNumber((int)(startDay.DayNumber + index * StepDays)));
                }
            }
        }
        if (additionalDates is not null)
        {
            foreach (var additional in additionalDates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var age = day.DayNumber - additional.DayNumber;
                if (age >= 0 && age < duration)
                {
                    AddOccurrence(additional);
                }
            }
        }
        result.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        cancellationToken.ThrowIfCancellationRequested();
        return result;

        void AddOccurrence(DateOnly occurrenceDay)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (exceptionDates?.Contains(occurrenceDay) == true || !includedStarts.Add(occurrenceDay))
            {
                return;
            }
            if (result.Count == limit)
            {
                throw new InvalidDataException("The selected day contains too many events.");
            }
            try
            {
                var start = occurrenceDay.ToDateTime(TimeOnly.MinValue);
                result.Add(baseInterval with { Start = start, EndExclusive = start.AddDays(duration) });
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException("An iCalendar recurrence exceeds the supported date range.", exception);
            }
        }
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
