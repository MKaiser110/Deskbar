using System.Globalization;

namespace Deskbar.Services;

internal readonly record struct ICalendarDateRecurrence(
    long StepDays, bool IsWeekly, byte WeekdayMask, int? Count, DateOnly? Until)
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
        byte? weekdays = null;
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
            else if (name.Equals("BYDAY", StringComparison.OrdinalIgnoreCase))
            {
                if (weekdays is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYDAY.");
                }
                weekdays = ParseWeekdays(value);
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
        var isDaily = frequency.Equals("DAILY", StringComparison.OrdinalIgnoreCase);
        var isWeekly = frequency.Equals("WEEKLY", StringComparison.OrdinalIgnoreCase);
        var daysPerStep = isDaily ? 1 : isWeekly ? 7 : 0;
        if (daysPerStep == 0)
        {
            throw new NotSupportedException("Only daily and weekly all-day recurrence is supported.");
        }
        if (weekdays is not null && !isWeekly)
        {
            throw new NotSupportedException("BYDAY is supported only for weekly all-day recurrence.");
        }
        if (count is not null && until is not null)
        {
            throw new InvalidDataException("An iCalendar recurrence cannot use both COUNT and UNTIL.");
        }
        return new ICalendarDateRecurrence((long)(interval ?? 1) * daysPerStep, isWeekly, weekdays ?? 0, count, until);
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
        var recurrenceStepDays = StepDays;
        var recurrenceWeekdayMask = WeekdayMask;
        var recurrenceCount = Count;
        var recurrenceUntil = Until;
        if (IsWeekly && WeekdayMask != 0)
        {
            if ((WeekdayMask & WeekdayBit(startDay.DayOfWeek)) == 0)
            {
                throw new InvalidDataException("A weekly iCalendar recurrence BYDAY must include DTSTART's weekday.");
            }
            AddWeeklyOccurrences();
        }
        else if (daysSinceStart >= 0)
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

        void AddWeeklyOccurrences()
        {
            if (daysSinceStart < 0)
            {
                return;
            }

            // Weekly periods use the default Monday boundary; explicit WKST remains unsupported.
            var weekStart = (long)startDay.DayNumber - MondayOffset(startDay.DayOfWeek);
            var firstDay = Math.Max((long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstPeriod = Math.Max(0, (firstDay - weekStart) / recurrenceStepDays);
            var lastPeriod = ((long)day.DayNumber - weekStart) / recurrenceStepDays;
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var periodStart = weekStart + period * recurrenceStepDays;
                for (var offset = 0; offset < 7; offset++)
                {
                    if ((recurrenceWeekdayMask & WeekdayBitForMondayOffset(offset)) == 0)
                    {
                        continue;
                    }

                    var occurrenceNumber = periodStart + offset;
                    if (occurrenceNumber < firstDay)
                    {
                        continue;
                    }
                    if (occurrenceNumber > day.DayNumber)
                    {
                        break;
                    }

                    var occurrenceDay = DateOnly.FromDayNumber((int)occurrenceNumber);
                    if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        WeeklyOccurrenceCountThrough(
                            startDay, weekStart, recurrenceStepDays, recurrenceWeekdayMask, occurrenceNumber) > count)
                    {
                        stop = true;
                        break;
                    }
                    if (++candidateCount > candidateLimit)
                    {
                        throw new InvalidDataException("The selected day contains too many events.");
                    }

                    AddOccurrence(occurrenceDay);
                }
            }
        }
    }

    private static byte ParseWeekdays(string value)
    {
        byte mask = 0;
        foreach (var day in value.Split(','))
        {
            var parsedDay = day.ToUpperInvariant() switch
            {
                "MO" => DayOfWeek.Monday,
                "TU" => DayOfWeek.Tuesday,
                "WE" => DayOfWeek.Wednesday,
                "TH" => DayOfWeek.Thursday,
                "FR" => DayOfWeek.Friday,
                "SA" => DayOfWeek.Saturday,
                "SU" => DayOfWeek.Sunday,
                _ => throw new InvalidDataException("An all-day weekly BYDAY value is invalid.")
            };
            var bit = WeekdayBit(parsedDay);
            if ((mask & bit) != 0)
            {
                throw new InvalidDataException("An all-day weekly BYDAY value contains a duplicate weekday.");
            }
            mask |= bit;
        }
        return mask;
    }

    private static long WeeklyOccurrenceCountThrough(
        DateOnly startDay, long weekStart, long stepDays, byte weekdayMask, long occurrenceNumber)
    {
        var firstOffset = (int)(startDay.DayNumber - weekStart);
        var period = (occurrenceNumber - weekStart) / stepDays;
        var occurrenceOffset = (int)(occurrenceNumber - (weekStart + period * stepDays));
        if (period == 0)
        {
            return CountWeekdays(weekdayMask, firstOffset, occurrenceOffset);
        }

        var firstWeekCount = CountWeekdays(weekdayMask, firstOffset, 6);
        var fullWeekCount = CountWeekdays(weekdayMask, 0, 6);
        return firstWeekCount + (period - 1) * fullWeekCount + CountWeekdays(weekdayMask, 0, occurrenceOffset);
    }

    private static int CountWeekdays(byte weekdayMask, int firstOffset, int lastOffset)
    {
        var count = 0;
        for (var offset = firstOffset; offset <= lastOffset; offset++)
        {
            if ((weekdayMask & WeekdayBitForMondayOffset(offset)) != 0)
            {
                count++;
            }
        }
        return count;
    }

    private static int MondayOffset(DayOfWeek day) => ((int)day + 6) % 7;

    private static byte WeekdayBitForMondayOffset(int offset) => (byte)(1 << ((offset + 1) % 7));

    private static byte WeekdayBit(DayOfWeek day) => (byte)(1 << (int)day);

    private static int PositiveInteger(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            throw new InvalidDataException("An iCalendar recurrence requires positive bounded integers.");
        }
        return number;
    }
}
