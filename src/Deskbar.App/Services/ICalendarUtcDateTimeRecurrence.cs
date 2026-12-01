using System.Globalization;

namespace Deskbar.Services;

internal readonly record struct ICalendarUtcDateTimeRecurrence(
    int Interval,
    ICalendarDateRecurrenceFrequency Frequency,
    byte WeekdayMask,
    int[]? MonthDays,
    int[]? Months,
    ICalendarRecurrenceByDay[]? MonthWeekdays,
    ICalendarRecurrenceByDay[]? YearlyWeekdays,
    int[]? SetPositions,
    int? Count,
    DateTime? UntilUtc)
{
    private const int MaxDateTimesPerType = 10_000;
    private const int UtcDateTimeLength = 16;

    public static ICalendarUtcDateTimeRecurrence Parse(ICalendarSourceProperty property)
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
        DateTime? untilUtc = null;
        ICalendarRecurrenceByDay[]? byDays = null;
        int[]? monthDays = null;
        int[]? months = null;
        ICalendarRecurrenceByDay[]? monthWeekdays = null;
        ICalendarRecurrenceByDay[]? yearlyWeekdays = null;
        int[]? setPositions = null;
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
                if (untilUtc is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate UNTIL.");
                }
                if (!DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var parsedUntil))
                {
                    throw new InvalidDataException("A timed recurrence UNTIL must be a valid UTC date-time.");
                }
                untilUtc = DateTime.SpecifyKind(parsedUntil, DateTimeKind.Utc);
            }
            else if (name.Equals("BYDAY", StringComparison.OrdinalIgnoreCase))
            {
                if (byDays is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYDAY.");
                }
                byDays = ICalendarDateRecurrence.ParseByDays(value);
            }
            else if (name.Equals("BYMONTHDAY", StringComparison.OrdinalIgnoreCase))
            {
                if (monthDays is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYMONTHDAY.");
                }
                monthDays = ICalendarDateRecurrence.ParseMonthDays(value);
            }
            else if (name.Equals("BYMONTH", StringComparison.OrdinalIgnoreCase))
            {
                if (months is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYMONTH.");
                }
                months = ICalendarDateRecurrence.ParseMonths(value);
            }
            else if (name.Equals("BYSETPOS", StringComparison.OrdinalIgnoreCase))
            {
                if (setPositions is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYSETPOS.");
                }
                setPositions = ICalendarDateRecurrence.ParseSetPositions(value);
            }
            else
            {
                throw new NotSupportedException("This timed recurrence rule contains unsupported parts.");
            }
        }

        if (frequency is null)
        {
            throw new InvalidDataException("An iCalendar recurrence rule is missing FREQ.");
        }
        var recurrenceFrequency = frequency.ToUpperInvariant() switch
        {
            "DAILY" => ICalendarDateRecurrenceFrequency.Daily,
            "WEEKLY" => ICalendarDateRecurrenceFrequency.Weekly,
            "MONTHLY" => ICalendarDateRecurrenceFrequency.Monthly,
            "YEARLY" => ICalendarDateRecurrenceFrequency.Yearly,
            _ => (ICalendarDateRecurrenceFrequency?)null
        };
        if (recurrenceFrequency is null)
        {
            throw new NotSupportedException("Only daily, weekly, monthly, and yearly UTC recurrence is supported for timed events.");
        }
        byte weekdayMask = 0;
        if (byDays is not null)
        {
            if (recurrenceFrequency == ICalendarDateRecurrenceFrequency.Weekly)
            {
                foreach (var byDay in byDays)
                {
                    if (byDay.Ordinal != 0)
                    {
                        throw new NotSupportedException("Weekly timed BYDAY values cannot use an ordinal.");
                    }
                    weekdayMask |= (byte)(1 << (int)byDay.Weekday);
                }
            }
            else if (recurrenceFrequency == ICalendarDateRecurrenceFrequency.Monthly)
            {
                monthWeekdays = byDays;
            }
            else if (recurrenceFrequency == ICalendarDateRecurrenceFrequency.Yearly)
            {
                yearlyWeekdays = byDays;
            }
            else
            {
                throw new NotSupportedException(
                    "Timed BYDAY is supported only for weekly, monthly or yearly UTC recurrence.");
            }
        }
        if (monthDays is not null &&
            recurrenceFrequency is not (ICalendarDateRecurrenceFrequency.Monthly or
                ICalendarDateRecurrenceFrequency.Yearly))
        {
            throw new NotSupportedException("Timed BYMONTHDAY is supported only for monthly or yearly UTC recurrence.");
        }
        if (months is not null && recurrenceFrequency != ICalendarDateRecurrenceFrequency.Yearly)
        {
            throw new NotSupportedException("Timed BYMONTH is supported only for yearly UTC recurrence.");
        }
        if (setPositions is not null &&
            recurrenceFrequency is not (ICalendarDateRecurrenceFrequency.Monthly or
                ICalendarDateRecurrenceFrequency.Yearly))
        {
            throw new NotSupportedException("Timed BYSETPOS is supported only for monthly or yearly UTC recurrence.");
        }
        if (setPositions is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Monthly &&
            monthDays is null && monthWeekdays is null)
        {
            throw new InvalidDataException("Monthly timed BYSETPOS requires BYDAY or BYMONTHDAY.");
        }
        if (setPositions is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Yearly &&
            monthDays is null && yearlyWeekdays is null && months is null)
        {
            throw new InvalidDataException("Yearly timed BYSETPOS requires BYDAY, BYMONTHDAY, or BYMONTH.");
        }
        if (setPositions is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Monthly &&
            (setPositions.Length > 62 || Array.Exists(setPositions, static position => position is < -31 or > 31)))
        {
            throw new InvalidDataException("A monthly timed BYSETPOS value is invalid.");
        }
        if (count is not null && untilUtc is not null)
        {
            throw new InvalidDataException("An iCalendar recurrence cannot use both COUNT and UNTIL.");
        }

        var intervalDays = interval ?? 1;
        var daysPerPeriod = recurrenceFrequency switch
        {
            ICalendarDateRecurrenceFrequency.Weekly => 7,
            ICalendarDateRecurrenceFrequency.Monthly => 0,
            ICalendarDateRecurrenceFrequency.Yearly => 0,
            _ => 1
        };
        if (daysPerPeriod != 0 &&
            intervalDays > DateTime.MaxValue.Ticks / TimeSpan.TicksPerDay / daysPerPeriod)
        {
            throw new InvalidDataException("The recurrence interval exceeds the supported date range.");
        }

        return new ICalendarUtcDateTimeRecurrence(
            intervalDays, recurrenceFrequency.Value, weekdayMask, monthDays, months,
            monthWeekdays, yearlyWeekdays, setPositions, count, untilUtc);
    }

    public static IReadOnlySet<DateTime> ReadDates(
        ICalendarEventFields fields, string propertyName, CancellationToken cancellationToken)
    {
        var dates = new HashSet<DateTime>();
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
                    throw new NotSupportedException($"This timed {propertyName} has unsupported parameters.");
                }
                if (valueType is not null || multiple)
                {
                    throw new InvalidDataException($"Invalid or duplicate timed {propertyName} VALUE parameter.");
                }
                valueType = value;
            }
            if (valueType is not null && !valueType.Equals("DATE-TIME", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"A timed {propertyName} must use DATE-TIME values.");
            }
            if (property.Value.Length > MaxDateTimesPerType * (UtcDateTimeLength + 1) - 1)
            {
                throw new InvalidDataException($"The timed {propertyName} value exceeds its size limit.");
            }

            foreach (var value in property.Value.Split(','))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++valuesSeen > MaxDateTimesPerType ||
                    !DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var parsedDateTime))
                {
                    throw new InvalidDataException($"A timed {propertyName} value is invalid or exceeds its count limit.");
                }
                dates.Add(DateTime.SpecifyKind(parsedDateTime, DateTimeKind.Utc));
            }
        }
        return dates;
    }

    public IReadOnlyList<ICalendarEventBaseInterval> OnRange(
        ICalendarEventBaseInterval baseInterval,
        DateTime rangeStartUtc,
        DateTime rangeEndUtc,
        int limit,
        CancellationToken cancellationToken,
        IReadOnlySet<DateTime>? exceptionDates = null,
        IReadOnlySet<DateTime>? additionalDates = null)
    {
        if (baseInterval.Kind != ICalendarDateTimeKind.Utc ||
            baseInterval.Fields.Start is not { Kind: ICalendarDateTimeKind.Utc } ||
            baseInterval.Fields.End is { Kind: not ICalendarDateTimeKind.Utc } ||
            baseInterval.Start.Kind != DateTimeKind.Utc ||
            baseInterval.EndExclusive.Kind != DateTimeKind.Utc ||
            rangeStartUtc.Kind != DateTimeKind.Utc ||
            rangeEndUtc.Kind != DateTimeKind.Utc ||
            rangeEndUtc <= rangeStartUtc)
        {
            throw new NotSupportedException("Timed recurrence requires a valid UTC event interval and query range.");
        }
        if (limit < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        var startTicks = baseInterval.Start.Ticks;
        var durationTicks = baseInterval.EndExclusive.Ticks - startTicks;
        var recurrenceInterval = Interval;
        var recurrenceWeekdayMask = WeekdayMask;
        var recurrenceMonthDays = MonthDays;
        var recurrenceMonths = Months;
        var recurrenceMonthWeekdays = MonthWeekdays;
        var recurrenceYearlyWeekdays = YearlyWeekdays;
        var recurrenceSetPositions = SetPositions;
        var recurrenceCount = Count;
        var recurrenceUntilUtc = UntilUtc;
        var daysPerPeriod = Frequency switch
        {
            ICalendarDateRecurrenceFrequency.Daily => 1L,
            ICalendarDateRecurrenceFrequency.Weekly => 7L,
            ICalendarDateRecurrenceFrequency.Monthly => 0L,
            ICalendarDateRecurrenceFrequency.Yearly => 0L,
            _ => throw new NotSupportedException("Only daily, weekly, monthly, and yearly UTC recurrence is supported for timed events.")
        };
        if (Interval <= 0 ||
            (daysPerPeriod != 0 &&
             Interval > DateTime.MaxValue.Ticks / TimeSpan.TicksPerDay / daysPerPeriod))
        {
            throw new InvalidDataException("The recurrence interval exceeds the supported date range.");
        }
        var rangeStartTicks = rangeStartUtc.Ticks;
        var rangeEndTicks = rangeEndUtc.Ticks;
        if (UntilUtc is { } untilUtc && untilUtc < baseInterval.Start)
        {
            throw new InvalidDataException("A timed recurrence UNTIL precedes DTSTART.");
        }

        var result = new List<ICalendarEventBaseInterval>();
        var includedStarts = new HashSet<DateTime>();
        if (Frequency == ICalendarDateRecurrenceFrequency.Weekly && WeekdayMask != 0)
        {
            var startDay = DateOnly.FromDateTime(baseInterval.Start);
            if ((WeekdayMask & ICalendarDateRecurrence.WeekdayBit(startDay.DayOfWeek)) == 0)
            {
                throw new InvalidDataException("A weekly timed BYDAY rule must include DTSTART's weekday.");
            }
            AddWeeklyOccurrences(startDay, daysPerPeriod * Interval);
        }
        else if (Frequency == ICalendarDateRecurrenceFrequency.Monthly &&
            (recurrenceMonthDays is not null || recurrenceMonthWeekdays is not null ||
                recurrenceSetPositions is not null))
        {
            var startDay = DateOnly.FromDateTime(baseInterval.Start);
            if (recurrenceMonthDays is not null &&
                !ICalendarDateRecurrence.MatchesMonthDay(recurrenceMonthDays, startDay))
            {
                throw new InvalidDataException("A monthly timed BYMONTHDAY rule must include DTSTART's day.");
            }
            if (recurrenceMonthWeekdays is not null &&
                !ICalendarDateRecurrence.MatchesMonthWeekday(recurrenceMonthWeekdays, startDay))
            {
                throw new InvalidDataException("A monthly timed BYDAY rule must include DTSTART's weekday.");
            }
            if (recurrenceSetPositions is { } monthlyPositions)
            {
                var matchingDays = ICalendarDateRecurrence.MonthlySelectorMask(
                    startDay.Year, startDay.Month, startDay.Day, recurrenceMonthDays, recurrenceMonthWeekdays);
                var selectedDays = ICalendarDateRecurrence.MonthlySetPositionMask(
                    matchingDays, DateTime.DaysInMonth(startDay.Year, startDay.Month), monthlyPositions);
                if ((selectedDays & (1U << (startDay.Day - 1))) == 0)
                {
                    throw new InvalidDataException("A monthly timed BYSETPOS rule must select DTSTART.");
                }
            }
            AddMonthlySelectorOccurrences(
                startDay, recurrenceMonthDays, recurrenceMonthWeekdays, recurrenceSetPositions);
        }
        else if (Frequency == ICalendarDateRecurrenceFrequency.Monthly)
        {
            AddMonthlyOccurrences(DateOnly.FromDateTime(baseInterval.Start));
        }
        else if (Frequency == ICalendarDateRecurrenceFrequency.Yearly &&
            (recurrenceMonthDays is not null || recurrenceMonths is not null || recurrenceYearlyWeekdays is not null))
        {
            var startDay = DateOnly.FromDateTime(baseInterval.Start);
            if (recurrenceMonthDays is not null &&
                !ICalendarDateRecurrence.MatchesMonthDay(recurrenceMonthDays, startDay))
            {
                throw new InvalidDataException("A yearly timed BYMONTHDAY rule must include DTSTART's day.");
            }
            if (recurrenceMonths is not null && Array.BinarySearch(recurrenceMonths, startDay.Month) < 0)
            {
                throw new InvalidDataException("A yearly timed BYMONTH rule must include DTSTART's month.");
            }
            if (recurrenceYearlyWeekdays is not null &&
                !ICalendarDateRecurrence.MatchesYearlyWeekday(
                    recurrenceYearlyWeekdays, startDay, recurrenceMonths is not null))
            {
                throw new InvalidDataException("A yearly timed BYDAY rule must include DTSTART's weekday.");
            }
            if (recurrenceSetPositions is { } yearlyPositions &&
                !ICalendarDateRecurrence.MatchesYearlySetPosition(
                    startDay.Year, recurrenceMonths ?? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12],
                    recurrenceMonthDays, recurrenceYearlyWeekdays, startDay.Day,
                    recurrenceMonths is not null, yearlyPositions, startDay))
            {
                throw new InvalidDataException("A yearly timed BYSETPOS rule must select DTSTART.");
            }
            AddYearlyOccurrences(
                startDay, recurrenceMonthDays, recurrenceMonths, recurrenceYearlyWeekdays,
                recurrenceSetPositions);
        }
        else if (Frequency == ICalendarDateRecurrenceFrequency.Yearly)
        {
            AddYearlyOccurrences(DateOnly.FromDateTime(baseInterval.Start), null, null, null, null);
        }
        else
        {
            var stepTicks = Interval * daysPerPeriod * TimeSpan.TicksPerDay;
            var firstIndex = durationTicks == 0
                ? Math.Max(0, CeilingDivide(rangeStartTicks - startTicks, stepTicks))
                : Math.Max(0, FloorDivide(rangeStartTicks - durationTicks - startTicks, stepTicks) + 1);
            var lastIndex = FloorDivide(rangeEndTicks - 1 - startTicks, stepTicks);
            if (Count is { } count)
            {
                lastIndex = Math.Min(lastIndex, count - 1L);
            }
            if (UntilUtc is { } endUtc)
            {
                lastIndex = Math.Min(lastIndex, (endUtc.Ticks - startTicks) / stepTicks);
            }
            if (lastIndex >= firstIndex)
            {
                var candidateCount = lastIndex - firstIndex + 1;
                var candidateLimit = (long)limit + (exceptionDates?.Count ?? 0);
                if (candidateCount > candidateLimit)
                {
                    throw new InvalidDataException("The selected day contains too many events.");
                }

                for (var index = firstIndex; index <= lastIndex; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var start = CreateOccurrenceStart(startTicks, index, stepTicks);
                    AddOccurrence(start);
                }
            }
        }

        if (additionalDates is not null)
        {
            foreach (var additional in additionalDates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddOccurrence(additional);
            }
        }

        result.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        cancellationToken.ThrowIfCancellationRequested();
        return result;

        void AddOccurrence(DateTime start)
        {
            if (!OverlapsRange(start) || exceptionDates?.Contains(start) == true || !includedStarts.Add(start))
            {
                return;
            }
            if (result.Count == limit)
            {
                throw new InvalidDataException("The selected day contains too many events.");
            }

            try
            {
                var end = start.AddTicks(durationTicks);
                result.Add(baseInterval with { Start = start, EndExclusive = end });
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException("A timed recurrence exceeds the supported date range.", exception);
            }
        }

        bool OverlapsRange(DateTime start)
        {
            if (durationTicks == 0)
            {
                return start.Ticks >= rangeStartTicks && start.Ticks < rangeEndTicks;
            }

            return start.Ticks < rangeEndTicks && start.Ticks + durationTicks > rangeStartTicks;
        }

        void AddWeeklyOccurrences(DateOnly startDay, long stepDays)
        {
            var ticksPerDay = TimeSpan.TicksPerDay;
            var startDayNumber = (long)startDay.DayNumber;
            var startWeek = startDayNumber - ICalendarDateRecurrence.MondayOffset(startDay.DayOfWeek);
            var timeOfDayTicks = startTicks % ticksPerDay;
            var firstStartTicks = durationTicks == 0
                ? rangeStartTicks
                : rangeStartTicks > durationTicks
                    ? rangeStartTicks - durationTicks + 1
                    : 0;
            firstStartTicks = Math.Max(firstStartTicks, startTicks);
            var firstStartDay = firstStartTicks / ticksPerDay;
            var lastStartDayTicks = rangeEndTicks - 1 - timeOfDayTicks;
            if (lastStartDayTicks < 0)
            {
                return;
            }

            var lastStartDay = lastStartDayTicks / ticksPerDay;
            if (lastStartDay < startDayNumber)
            {
                return;
            }
            var firstPeriod = Math.Max(0, (firstStartDay - startWeek) / stepDays);
            var lastPeriod = (lastStartDay - startWeek) / stepDays;
            var candidateLimit = (long)limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0L;
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var periodStart = startWeek + period * stepDays;
                for (var offset = 0; offset < 7; offset++)
                {
                    if ((recurrenceWeekdayMask &
                        ICalendarDateRecurrence.WeekdayBitForMondayOffset(offset)) == 0)
                    {
                        continue;
                    }

                    var occurrenceDay = periodStart + offset;
                    if (occurrenceDay < firstStartDay)
                    {
                        continue;
                    }
                    if (occurrenceDay > lastStartDay)
                    {
                        break;
                    }

                    var occurrenceTicks = occurrenceDay * ticksPerDay + timeOfDayTicks;
                    if (recurrenceUntilUtc is { } untilUtc && occurrenceTicks > untilUtc.Ticks)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        ICalendarDateRecurrence.WeeklyOccurrenceCountThrough(
                            DateOnly.FromDayNumber((int)startDayNumber),
                            startWeek, stepDays, recurrenceWeekdayMask, occurrenceDay) > count)
                    {
                        stop = true;
                        break;
                    }

                    var occurrence = new DateTime(occurrenceTicks, DateTimeKind.Utc);
                    if (!OverlapsRange(occurrence))
                    {
                        continue;
                    }
                    if (++candidateCount > candidateLimit)
                    {
                        throw new InvalidDataException("The selected day contains too many events.");
                    }

                    AddOccurrence(occurrence);
                }
            }
        }

        void AddMonthlySelectorOccurrences(
            DateOnly startDay, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays, int[]? positions)
        {
            var ticksPerDay = TimeSpan.TicksPerDay;
            var timeOfDayTicks = startTicks % ticksPerDay;
            var firstStartTicks = durationTicks == 0
                ? rangeStartTicks
                : rangeStartTicks > durationTicks
                    ? rangeStartTicks - durationTicks + 1
                    : 0;
            firstStartTicks = Math.Max(firstStartTicks, startTicks);
            var firstStartDay = DateOnly.FromDayNumber((int)(firstStartTicks / ticksPerDay));
            var lastStartDayTicks = rangeEndTicks - 1 - timeOfDayTicks;
            if (lastStartDayTicks < 0)
            {
                return;
            }

            var lastStartDay = DateOnly.FromDayNumber((int)(lastStartDayTicks / ticksPerDay));
            if (lastStartDay < startDay)
            {
                return;
            }

            var startMonthIndex = ICalendarDateRecurrence.MonthIndex(startDay);
            var firstMonthDelta = ICalendarDateRecurrence.MonthIndex(firstStartDay) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (ICalendarDateRecurrence.MonthIndex(lastStartDay) - startMonthIndex) /
                recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var daysBeforeStart = positions is not null
                ? ICalendarDateRecurrence.CountMonthlySetPositionMatches(
                    startDay.Year, startDay.Month, monthDays, weekdays, startDay.Day, positions,
                    1, startDay.Day - 1)
                : ICalendarDateRecurrence.MonthlySelectorMatchCount(
                    startDay.Year, startDay.Month, startDay.Day, monthDays, weekdays, 1, startDay.Day - 1);
            var countPrefix = recurrenceCount is not null
                ? positions is not null
                    ? ICalendarDateRecurrence.BuildMonthlySetPositionCountPrefix(
                        startMonthIndex, recurrenceInterval, monthDays, weekdays, startDay.Day, positions)
                    : ICalendarDateRecurrence.BuildMonthlySelectorCountPrefix(
                        startMonthIndex, recurrenceInterval, startDay.Day, monthDays, weekdays)
                : null;
            var candidateLimit = (long)limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0L;
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                var daysInMonth = DateTime.DaysInMonth(year, month);
                var matchingDays = ICalendarDateRecurrence.MonthlySelectorMask(
                    year, month, startDay.Day, monthDays, weekdays);
                if (positions is not null)
                {
                    matchingDays = ICalendarDateRecurrence.MonthlySetPositionMask(
                        matchingDays, daysInMonth, positions);
                }
                for (var dayOfMonth = 1; dayOfMonth <= daysInMonth; dayOfMonth++)
                {
                    if ((matchingDays & (1U << (dayOfMonth - 1))) == 0)
                    {
                        continue;
                    }

                    var occurrenceDay = new DateOnly(year, month, dayOfMonth);
                    if (occurrenceDay < firstStartDay)
                    {
                        continue;
                    }
                    if (occurrenceDay > lastStartDay)
                    {
                        stop = true;
                        break;
                    }

                    var occurrenceTicks = (long)occurrenceDay.DayNumber * ticksPerDay + timeOfDayTicks;
                    if (recurrenceUntilUtc is { } untilUtc && occurrenceTicks > untilUtc.Ticks)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        (positions is not null
                            ? ICalendarDateRecurrence.MonthlySetPositionOccurrenceCountThrough(
                                period, occurrenceDay.Day, startMonthIndex, recurrenceInterval, monthDays,
                                weekdays, startDay.Day, positions, countPrefix!, daysBeforeStart)
                            : ICalendarDateRecurrence.MonthlySelectorOccurrenceCountThrough(
                                period, occurrenceDay.Day, startMonthIndex, recurrenceInterval, startDay.Day,
                                monthDays, weekdays, countPrefix!, daysBeforeStart)) > count)
                    {
                        stop = true;
                        break;
                    }

                    var occurrence = new DateTime(occurrenceTicks, DateTimeKind.Utc);
                    if (!OverlapsRange(occurrence))
                    {
                        continue;
                    }
                    if (++candidateCount > candidateLimit)
                    {
                        throw new InvalidDataException("The selected day contains too many events.");
                    }

                    AddOccurrence(occurrence);
                }
            }
        }

        void AddMonthlyOccurrences(DateOnly startDay)
        {
            var ticksPerDay = TimeSpan.TicksPerDay;
            var timeOfDayTicks = startTicks % ticksPerDay;
            var firstStartTicks = durationTicks == 0
                ? rangeStartTicks
                : rangeStartTicks > durationTicks
                    ? rangeStartTicks - durationTicks + 1
                    : 0;
            firstStartTicks = Math.Max(firstStartTicks, startTicks);
            var firstStartDay = DateOnly.FromDayNumber((int)(firstStartTicks / ticksPerDay));
            var lastStartDayTicks = rangeEndTicks - 1 - timeOfDayTicks;
            if (lastStartDayTicks < 0)
            {
                return;
            }

            var lastStartDay = DateOnly.FromDayNumber((int)(lastStartDayTicks / ticksPerDay));
            if (lastStartDay < startDay)
            {
                return;
            }

            var startMonthIndex = ICalendarDateRecurrence.MonthIndex(startDay);
            var firstMonthDelta = ICalendarDateRecurrence.MonthIndex(firstStartDay) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (ICalendarDateRecurrence.MonthIndex(lastStartDay) - startMonthIndex) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var countPrefix = recurrenceCount is not null && startDay.Day > 28
                ? ICalendarDateRecurrence.BuildMonthlyCountPrefix(
                    startMonthIndex, recurrenceInterval, startDay.Day)
                : null;
            var candidateLimit = (long)limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0L;
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                if (startDay.Day > DateTime.DaysInMonth(year, month))
                {
                    continue;
                }

                var occurrenceDay = new DateOnly(year, month, startDay.Day);
                if (occurrenceDay < firstStartDay || occurrenceDay > lastStartDay)
                {
                    continue;
                }

                var occurrenceTicks = (long)occurrenceDay.DayNumber * ticksPerDay + timeOfDayTicks;
                if (recurrenceUntilUtc is { } untilUtc && occurrenceTicks > untilUtc.Ticks)
                {
                    break;
                }
                if (recurrenceCount is { } count &&
                    ICalendarDateRecurrence.MonthlyOccurrenceCountThrough(
                        period, startDay.Day, countPrefix) > count)
                {
                    break;
                }

                var occurrence = new DateTime(occurrenceTicks, DateTimeKind.Utc);
                if (!OverlapsRange(occurrence))
                {
                    continue;
                }
                if (++candidateCount > candidateLimit)
                {
                    throw new InvalidDataException("The selected day contains too many events.");
                }

                AddOccurrence(occurrence);
            }
        }

        void AddYearlyOccurrences(
            DateOnly startDay, int[]? monthDays, int[]? months, ICalendarRecurrenceByDay[]? weekdays,
            int[]? positions)
        {
            var ticksPerDay = TimeSpan.TicksPerDay;
            var timeOfDayTicks = startTicks % ticksPerDay;
            var firstStartTicks = durationTicks == 0
                ? rangeStartTicks
                : rangeStartTicks > durationTicks
                    ? rangeStartTicks - durationTicks + 1
                    : 0;
            firstStartTicks = Math.Max(firstStartTicks, startTicks);
            var firstStartDay = DateOnly.FromDayNumber((int)(firstStartTicks / ticksPerDay));
            var lastStartDayTicks = rangeEndTicks - 1 - timeOfDayTicks;
            if (lastStartDayTicks < 0)
            {
                return;
            }

            var lastStartDay = DateOnly.FromDayNumber((int)(lastStartDayTicks / ticksPerDay));
            if (lastStartDay < startDay)
            {
                return;
            }

            var firstYearDelta = (long)firstStartDay.Year - startDay.Year;
            var firstPeriod = Math.Max(0, (firstYearDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (lastStartDay.Year - startDay.Year) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var selectedMonths = months ?? (monthDays is not null
                ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]
                : weekdays is not null
                    ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]
                    : [startDay.Month]);
            var byMonthSpecified = months is not null;
            var countPrefix = recurrenceCount is not null
                ? ICalendarDateRecurrence.BuildYearlyCountPrefix(
                    startDay.Year, recurrenceInterval, selectedMonths, monthDays, weekdays,
                    startDay.Day, byMonthSpecified, positions)
                : null;
            var datesBeforeStart = recurrenceCount is not null
                ? ICalendarDateRecurrence.CountYearlySelectedOccurrencesBefore(
                    startDay.Year, selectedMonths, monthDays, weekdays, startDay.Day, byMonthSpecified,
                    startDay.Month, startDay.Day, positions)
                : 0;
            var candidateLimit = (long)limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0L;
            var stop = false;
            Span<int> yearlyCandidateDays = stackalloc int[positions is null ? 0 : 366];
            Span<bool> yearlySelectedDays = stackalloc bool[positions is null ? 0 : 366];

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var year = (int)(startDay.Year + period * recurrenceInterval);
                if (positions is not null)
                {
                    var candidateDayCount = ICalendarDateRecurrence.FillYearlyCandidateDays(
                        year, selectedMonths, monthDays, weekdays, startDay.Day, byMonthSpecified,
                        yearlyCandidateDays);
                    ICalendarDateRecurrence.SelectYearlySetPositionDays(
                        yearlyCandidateDays[..candidateDayCount], positions, yearlySelectedDays);
                }
                foreach (var month in selectedMonths)
                {
                    if (period == 0 && month < startDay.Month)
                    {
                        continue;
                    }

                    var daysInMonth = DateTime.DaysInMonth(year, month);
                    var matchingDays = ICalendarDateRecurrence.YearlyMonthDayMask(
                        year, month, startDay.Day, monthDays, weekdays, byMonthSpecified);
                    for (var dayOfMonth = 1; dayOfMonth <= daysInMonth; dayOfMonth++)
                    {
                        if ((matchingDays & (1U << (dayOfMonth - 1))) == 0)
                        {
                            continue;
                        }

                        var occurrenceDay = new DateOnly(year, month, dayOfMonth);
                        if (positions is not null && !yearlySelectedDays[occurrenceDay.DayOfYear - 1])
                        {
                            continue;
                        }
                        if (occurrenceDay < firstStartDay)
                        {
                            continue;
                        }
                        if (occurrenceDay > lastStartDay)
                        {
                            stop = true;
                            break;
                        }

                        var occurrenceTicks = (long)occurrenceDay.DayNumber * ticksPerDay + timeOfDayTicks;
                        if (recurrenceUntilUtc is { } untilUtc && occurrenceTicks > untilUtc.Ticks)
                        {
                            stop = true;
                            break;
                        }
                        if (recurrenceCount is { } count &&
                            ICalendarDateRecurrence.YearlyOccurrenceCountThrough(
                                period, month, dayOfMonth, startDay.Year, recurrenceInterval,
                                selectedMonths, monthDays, weekdays, startDay.Day, byMonthSpecified,
                                positions, countPrefix!, datesBeforeStart) > count)
                        {
                            stop = true;
                            break;
                        }

                        var occurrence = new DateTime(occurrenceTicks, DateTimeKind.Utc);
                        if (!OverlapsRange(occurrence))
                        {
                            continue;
                        }
                        if (++candidateCount > candidateLimit)
                        {
                            throw new InvalidDataException("The selected day contains too many events.");
                        }

                        AddOccurrence(occurrence);
                    }
                    if (stop)
                    {
                        break;
                    }
                }
            }
        }
    }

    private static int PositiveInteger(string value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result <= 0)
        {
            throw new InvalidDataException("A recurrence interval or count must be a positive integer.");
        }
        return result;
    }

    private static DateTime CreateOccurrenceStart(long startTicks, long index, long stepTicks)
    {
        try
        {
            return new DateTime(checked(startTicks + index * stepTicks), DateTimeKind.Utc);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException("A timed recurrence exceeds the supported date range.", exception);
        }
        catch (OverflowException exception)
        {
            throw new InvalidDataException("A timed recurrence exceeds the supported date range.", exception);
        }
    }

    private static long FloorDivide(long dividend, long divisor)
    {
        var quotient = dividend / divisor;
        return dividend % divisor < 0 ? quotient - 1 : quotient;
    }

    private static long CeilingDivide(long dividend, long divisor)
    {
        var quotient = dividend / divisor;
        return dividend % divisor > 0 ? quotient + 1 : quotient;
    }
}
