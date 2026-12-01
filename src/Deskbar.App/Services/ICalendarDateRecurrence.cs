using System.Globalization;

namespace Deskbar.Services;

internal enum ICalendarDateRecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly
}

internal readonly record struct ICalendarRecurrenceByDay(DayOfWeek Weekday, int Ordinal);

internal readonly record struct ICalendarDateRecurrence(
    int Interval, ICalendarDateRecurrenceFrequency Frequency, byte WeekdayMask,
    ICalendarRecurrenceByDay[]? MonthWeekdays, ICalendarRecurrenceByDay[]? YearlyWeekdays,
    int[]? MonthDays, int[]? Months, int[]? SetPositions, int? Count, DateOnly? Until)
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
        ICalendarRecurrenceByDay[]? byDays = null;
        int[]? monthDays = null;
        int[]? months = null;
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
                if (byDays is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYDAY.");
                }
                byDays = ParseByDays(value);
            }
            else if (name.Equals("BYMONTHDAY", StringComparison.OrdinalIgnoreCase))
            {
                if (monthDays is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYMONTHDAY.");
                }
                monthDays = ParseMonthDays(value);
            }
            else if (name.Equals("BYMONTH", StringComparison.OrdinalIgnoreCase))
            {
                if (months is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYMONTH.");
                }
                months = ParseMonths(value);
            }
            else if (name.Equals("BYSETPOS", StringComparison.OrdinalIgnoreCase))
            {
                if (setPositions is not null)
                {
                    throw new InvalidDataException("An iCalendar recurrence rule has duplicate BYSETPOS.");
                }
                setPositions = ParseSetPositions(value);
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
        ICalendarDateRecurrenceFrequency? recurrenceFrequency = frequency.ToUpperInvariant() switch
        {
            "DAILY" => ICalendarDateRecurrenceFrequency.Daily,
            "WEEKLY" => ICalendarDateRecurrenceFrequency.Weekly,
            "MONTHLY" => ICalendarDateRecurrenceFrequency.Monthly,
            "YEARLY" => ICalendarDateRecurrenceFrequency.Yearly,
            _ => null
        };
        if (recurrenceFrequency is null)
        {
            throw new NotSupportedException("Only daily, weekly, monthly, and yearly all-day recurrence is supported.");
        }
        byte weekdayMask = 0;
        ICalendarRecurrenceByDay[]? monthWeekdays = null;
        ICalendarRecurrenceByDay[]? yearlyWeekdays = null;
        if (byDays is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Weekly)
        {
            foreach (var byDay in byDays)
            {
                if (byDay.Ordinal != 0)
                {
                    throw new InvalidDataException("Weekly BYDAY values cannot use an ordinal.");
                }
                var bit = WeekdayBit(byDay.Weekday);
                if ((weekdayMask & bit) != 0)
                {
                    throw new InvalidDataException("A weekly BYDAY value contains a duplicate weekday.");
                }
                weekdayMask |= bit;
            }
        }
        else if (byDays is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Monthly)
        {
            monthWeekdays = byDays;
        }
        else if (byDays is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Yearly)
        {
            yearlyWeekdays = byDays;
        }
        else if (byDays is not null)
        {
            throw new NotSupportedException("BYDAY is supported only for weekly, monthly, or yearly all-day recurrence.");
        }
        if (monthDays is not null &&
            recurrenceFrequency is not (ICalendarDateRecurrenceFrequency.Monthly or ICalendarDateRecurrenceFrequency.Yearly))
        {
            throw new NotSupportedException("BYMONTHDAY is supported only for monthly or yearly all-day recurrence.");
        }
        if (months is not null && recurrenceFrequency != ICalendarDateRecurrenceFrequency.Yearly)
        {
            throw new NotSupportedException("BYMONTH is supported only for yearly all-day recurrence.");
        }
        if (setPositions is not null &&
            recurrenceFrequency is not (ICalendarDateRecurrenceFrequency.Monthly or ICalendarDateRecurrenceFrequency.Yearly))
        {
            throw new NotSupportedException("BYSETPOS is supported only for monthly or yearly all-day recurrence.");
        }
        if (setPositions is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Monthly &&
            monthDays is null && monthWeekdays is null)
        {
            throw new InvalidDataException("Monthly BYSETPOS requires BYDAY or BYMONTHDAY.");
        }
        if (setPositions is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Yearly &&
            monthDays is null && yearlyWeekdays is null && months is null)
        {
            throw new InvalidDataException("Yearly BYSETPOS requires BYDAY, BYMONTHDAY, or BYMONTH.");
        }
        if (setPositions is not null && recurrenceFrequency == ICalendarDateRecurrenceFrequency.Monthly &&
            (setPositions.Length > 62 || Array.Exists(setPositions, static position => position is < -31 or > 31)))
        {
            throw new InvalidDataException("A monthly BYSETPOS value is invalid.");
        }
        if (count is not null && until is not null)
        {
            throw new InvalidDataException("An iCalendar recurrence cannot use both COUNT and UNTIL.");
        }
        return new ICalendarDateRecurrence(
            interval ?? 1, recurrenceFrequency.Value, weekdayMask, monthWeekdays, yearlyWeekdays,
            monthDays, months, setPositions, count, until);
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
            throw new NotSupportedException("Only daily, weekly, monthly, and yearly all-day recurrence is supported.");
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
        var recurrenceStepDays = (long)Interval *
            (Frequency == ICalendarDateRecurrenceFrequency.Weekly ? 7 : 1);
        var recurrenceInterval = Interval;
        var recurrenceWeekdayMask = WeekdayMask;
        var recurrenceMonthWeekdays = MonthWeekdays;
        var recurrenceYearlyWeekdays = YearlyWeekdays;
        var recurrenceMonthDays = MonthDays;
        var recurrenceMonths = Months;
        var recurrenceSetPositions = SetPositions;
        var recurrenceCount = Count;
        var recurrenceUntil = Until;
        if (Frequency == ICalendarDateRecurrenceFrequency.Monthly &&
            recurrenceMonthDays is { } selectedMonthDays &&
            !MatchesMonthDay(selectedMonthDays, startDay))
        {
            throw new InvalidDataException("A monthly iCalendar recurrence BYMONTHDAY must include DTSTART.");
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Yearly &&
            recurrenceMonthDays is { } yearlySelectedMonthDays &&
            !MatchesMonthDay(yearlySelectedMonthDays, startDay))
        {
            throw new InvalidDataException("A yearly iCalendar recurrence BYMONTHDAY must include DTSTART.");
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Yearly &&
            recurrenceYearlyWeekdays is { } yearlyWeekdays &&
            !MatchesYearlyWeekday(yearlyWeekdays, startDay, recurrenceMonths is not null))
        {
            throw new InvalidDataException("A yearly iCalendar recurrence BYDAY must select DTSTART.");
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Monthly &&
            recurrenceMonthWeekdays is { } selectedWeekdays &&
            !MatchesMonthWeekday(selectedWeekdays, startDay))
        {
            throw new InvalidDataException("A monthly iCalendar recurrence BYDAY must include DTSTART.");
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Monthly &&
            recurrenceSetPositions is { } selectedPositions)
        {
            var selectedDays = MonthlySelectorMask(
                startDay.Year, startDay.Month, startDay.Day, recurrenceMonthDays, recurrenceMonthWeekdays);
            selectedDays = MonthlySetPositionMask(
                selectedDays, DateTime.DaysInMonth(startDay.Year, startDay.Month), selectedPositions);
            if ((selectedDays & (1U << (startDay.Day - 1))) == 0)
            {
                throw new InvalidDataException("A monthly iCalendar recurrence BYSETPOS must select DTSTART.");
            }
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Yearly &&
            recurrenceMonths is { } selectedMonths &&
            Array.BinarySearch(selectedMonths, startDay.Month) < 0)
        {
            throw new InvalidDataException("A yearly iCalendar recurrence BYMONTH must include DTSTART's month.");
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Yearly &&
            recurrenceSetPositions is { } yearlyPositions &&
            !MatchesYearlySetPosition(
                startDay.Year, SelectedYearMonths(), recurrenceMonthDays, recurrenceYearlyWeekdays,
                startDay.Day, recurrenceMonths is not null, yearlyPositions, startDay))
        {
            throw new InvalidDataException("A yearly iCalendar recurrence BYSETPOS must select DTSTART.");
        }
        if (Frequency == ICalendarDateRecurrenceFrequency.Yearly)
        {
            AddYearlyOccurrences();
        }
        else if (Frequency == ICalendarDateRecurrenceFrequency.Monthly)
        {
            AddMonthlyOccurrences();
        }
        else if (Frequency == ICalendarDateRecurrenceFrequency.Weekly && WeekdayMask != 0)
        {
            if ((WeekdayMask & WeekdayBit(startDay.DayOfWeek)) == 0)
            {
                throw new InvalidDataException("A weekly iCalendar recurrence BYDAY must include DTSTART's weekday.");
            }
            AddWeeklyOccurrences();
        }
        else if (daysSinceStart >= 0)
        {
            var first = daysSinceStart < duration ? 0 : (daysSinceStart - duration) / recurrenceStepDays + 1;
            var last = daysSinceStart / recurrenceStepDays;
            if (Count is { } count)
            {
                last = Math.Min(last, count - 1);
            }
            if (Until is { } endDate)
            {
                last = Math.Min(last, (endDate.DayNumber - startDay.DayNumber) / recurrenceStepDays);
            }
            if (last >= first)
            {
                if (last - first + 1 > limit + (exceptionDates?.Count ?? 0))
                {
                    throw new InvalidDataException("The selected day contains too many events.");
                }
                for (var index = first; index <= last; index++)
                {
                    AddOccurrence(DateOnly.FromDayNumber((int)(startDay.DayNumber + index * recurrenceStepDays)));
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

        void AddMonthlyOccurrences()
        {
            if (daysSinceStart < 0)
            {
                return;
            }
            if (recurrenceSetPositions is not null)
            {
                AddMonthlySetPositionOccurrences();
                return;
            }
            if (recurrenceMonthDays is not null && recurrenceMonthWeekdays is not null)
            {
                AddMonthlyCombinedOccurrences();
                return;
            }
            if (recurrenceMonthDays is not null)
            {
                AddMonthlyMonthDayOccurrences();
                return;
            }
            if (recurrenceMonthWeekdays is not null)
            {
                AddMonthlyWeekdayOccurrences();
                return;
            }

            var firstDayNumber = Math.Max(
                (long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstMonth = DateOnly.FromDayNumber((int)firstDayNumber);
            var startMonthIndex = MonthIndex(startDay);
            var firstMonthDelta = MonthIndex(firstMonth) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (MonthIndex(day) - startMonthIndex) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }
            var countPrefix = recurrenceCount is not null && startDay.Day > 28
                ? BuildMonthlyCountPrefix(startMonthIndex, recurrenceInterval, startDay.Day)
                : null;
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                if (startDay.Day > DateTime.DaysInMonth(year, month))
                {
                    continue;
                }

                var occurrenceDay = new DateOnly(year, month, startDay.Day);
                if (occurrenceDay.DayNumber < firstDayNumber)
                {
                    continue;
                }
                if (occurrenceDay > day)
                {
                    break;
                }
                if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                {
                    break;
                }
                if (recurrenceCount is { } count &&
                    MonthlyOccurrenceCountThrough(period, startDay.Day, countPrefix) > count)
                {
                    break;
                }
                if (++candidateCount > candidateLimit)
                {
                    throw new InvalidDataException("The selected day contains too many events.");
                }

                AddOccurrence(occurrenceDay);
            }
        }

        void AddMonthlySetPositionOccurrences()
        {
            var selectedPositions = recurrenceSetPositions ??
                throw new InvalidOperationException("The monthly BYSETPOS values are unavailable.");
            var firstDayNumber = Math.Max(
                (long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstMonth = DateOnly.FromDayNumber((int)firstDayNumber);
            var startMonthIndex = MonthIndex(startDay);
            var firstMonthDelta = MonthIndex(firstMonth) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (MonthIndex(day) - startMonthIndex) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var countPrefix = recurrenceCount is not null
                ? BuildMonthlySetPositionCountPrefix(
                    startMonthIndex, recurrenceInterval, recurrenceMonthDays, recurrenceMonthWeekdays,
                    startDay.Day, selectedPositions)
                : null;
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var daysBeforeStart = CountMonthlySetPositionMatches(
                startDay.Year, startDay.Month, recurrenceMonthDays, recurrenceMonthWeekdays,
                startDay.Day, selectedPositions, 1, startDay.Day - 1);
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                var daysInMonth = DateTime.DaysInMonth(year, month);
                var matchingDays = MonthlySetPositionMask(
                    MonthlySelectorMask(year, month, startDay.Day, recurrenceMonthDays, recurrenceMonthWeekdays),
                    daysInMonth, selectedPositions);
                for (var monthDay = 1; monthDay <= daysInMonth; monthDay++)
                {
                    if ((matchingDays & (1U << (monthDay - 1))) == 0)
                    {
                        continue;
                    }

                    var occurrenceDay = new DateOnly(year, month, monthDay);
                    if (occurrenceDay.DayNumber < firstDayNumber)
                    {
                        continue;
                    }
                    if (occurrenceDay > day)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        MonthlySetPositionOccurrenceCountThrough(
                            period, monthDay, startMonthIndex, recurrenceInterval, recurrenceMonthDays,
                            recurrenceMonthWeekdays, startDay.Day, selectedPositions, countPrefix!,
                            daysBeforeStart) > count)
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

        void AddMonthlyMonthDayOccurrences()
        {
            if (daysSinceStart < 0)
            {
                return;
            }

            var selectedMonthDays = recurrenceMonthDays ??
                throw new InvalidOperationException("The monthly BYMONTHDAY values are unavailable.");
            var firstDayNumber = Math.Max(
                (long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstMonth = DateOnly.FromDayNumber((int)firstDayNumber);
            var startMonthIndex = MonthIndex(startDay);
            var firstMonthDelta = MonthIndex(firstMonth) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (MonthIndex(day) - startMonthIndex) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var countPrefix = recurrenceCount is not null
                ? BuildMonthlyMonthDayCountPrefix(startMonthIndex, recurrenceInterval, selectedMonthDays)
                : null;
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var daysBeforeStart = CountMonthDayMatches(
                DateTime.DaysInMonth(startDay.Year, startDay.Month), selectedMonthDays, 1, startDay.Day - 1);
            Span<int> occurrenceDays = stackalloc int[62];
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                var daysInMonth = DateTime.DaysInMonth(year, month);
                var occurrenceDayCount = 0;
                uint occurrenceMask = 0;
                foreach (var monthDay in selectedMonthDays)
                {
                    var monthDayNumber = monthDay > 0 ? monthDay : daysInMonth + monthDay + 1;
                    if (monthDayNumber < 1 || monthDayNumber > daysInMonth)
                    {
                        continue;
                    }

                    var bit = 1U << (monthDayNumber - 1);
                    if ((occurrenceMask & bit) == 0)
                    {
                        occurrenceMask |= bit;
                        occurrenceDays[occurrenceDayCount++] = monthDayNumber;
                    }
                }
                occurrenceDays[..occurrenceDayCount].Sort();

                for (var index = 0; index < occurrenceDayCount; index++)
                {
                    var occurrenceDay = new DateOnly(year, month, occurrenceDays[index]);
                    if (occurrenceDay.DayNumber < firstDayNumber)
                    {
                        continue;
                    }
                    if (occurrenceDay > day)
                    {
                        break;
                    }
                    if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        MonthlyMonthDayOccurrenceCountThrough(
                            period, occurrenceDays[index], startMonthIndex, recurrenceInterval, selectedMonthDays,
                            countPrefix!, daysBeforeStart) > count)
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

        void AddMonthlyCombinedOccurrences()
        {
            if (daysSinceStart < 0)
            {
                return;
            }

            var selectedMonthDays = recurrenceMonthDays ??
                throw new InvalidOperationException("The monthly BYMONTHDAY values are unavailable.");
            var selectedWeekdays = recurrenceMonthWeekdays ??
                throw new InvalidOperationException("The monthly BYDAY values are unavailable.");
            var firstDayNumber = Math.Max(
                (long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstMonth = DateOnly.FromDayNumber((int)firstDayNumber);
            var startMonthIndex = MonthIndex(startDay);
            var firstMonthDelta = MonthIndex(firstMonth) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (MonthIndex(day) - startMonthIndex) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var countPrefix = recurrenceCount is not null
                ? BuildMonthlyCombinedCountPrefix(startMonthIndex, recurrenceInterval, selectedMonthDays, selectedWeekdays)
                : null;
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var daysBeforeStart = CountMonthlyCombinedMatches(
                startDay.Year, startDay.Month, selectedMonthDays, selectedWeekdays, 1, startDay.Day - 1);
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                var daysInMonth = DateTime.DaysInMonth(year, month);
                var matchingDays = MonthDayMask(
                    daysInMonth, selectedMonthDays) &
                    MonthWeekdayMask(year, month, selectedWeekdays);
                for (var monthDay = 1; monthDay <= daysInMonth; monthDay++)
                {
                    if ((matchingDays & (1U << (monthDay - 1))) == 0)
                    {
                        continue;
                    }

                    var occurrenceDay = new DateOnly(year, month, monthDay);
                    if (occurrenceDay.DayNumber < firstDayNumber)
                    {
                        continue;
                    }
                    if (occurrenceDay > day)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        MonthlyCombinedOccurrenceCountThrough(
                            period, monthDay, startMonthIndex, recurrenceInterval, selectedMonthDays,
                            selectedWeekdays, countPrefix!, daysBeforeStart) > count)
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

        void AddMonthlyWeekdayOccurrences()
        {
            if (daysSinceStart < 0)
            {
                return;
            }

            var selectedWeekdays = recurrenceMonthWeekdays ??
                throw new InvalidOperationException("The monthly BYDAY values are unavailable.");
            var firstDayNumber = Math.Max(
                (long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstMonth = DateOnly.FromDayNumber((int)firstDayNumber);
            var startMonthIndex = MonthIndex(startDay);
            var firstMonthDelta = MonthIndex(firstMonth) - startMonthIndex;
            var firstPeriod = Math.Max(0, (firstMonthDelta + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (MonthIndex(day) - startMonthIndex) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var countPrefix = recurrenceCount is not null
                ? BuildMonthlyWeekdayCountPrefix(startMonthIndex, recurrenceInterval, selectedWeekdays)
                : null;
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var daysBeforeStart = CountMonthlyWeekdayMatches(
                startDay.Year, startDay.Month, selectedWeekdays, 1, startDay.Day - 1);
            var stop = false;

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var targetMonth = startMonthIndex + period * recurrenceInterval;
                var year = (int)(targetMonth / 12) + 1;
                var month = (int)(targetMonth % 12) + 1;
                var daysInMonth = DateTime.DaysInMonth(year, month);
                var matchingDays = MonthWeekdayMask(year, month, selectedWeekdays);
                for (var monthDay = 1; monthDay <= daysInMonth; monthDay++)
                {
                    if ((matchingDays & (1U << (monthDay - 1))) == 0)
                    {
                        continue;
                    }

                    var occurrenceDay = new DateOnly(year, month, monthDay);
                    if (occurrenceDay.DayNumber < firstDayNumber)
                    {
                        continue;
                    }
                    if (occurrenceDay > day)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                    {
                        stop = true;
                        break;
                    }
                    if (recurrenceCount is { } count &&
                        MonthlyWeekdayOccurrenceCountThrough(
                            period, monthDay, startMonthIndex, recurrenceInterval, selectedWeekdays,
                            countPrefix!, daysBeforeStart) > count)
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

        int[] SelectedYearMonths()
        {
            if (recurrenceMonths is not null)
            {
                return recurrenceMonths;
            }
            return recurrenceMonthDays is not null || recurrenceYearlyWeekdays is not null
                ? [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]
                : [startDay.Month];
        }

        void AddYearlyOccurrences()
        {
            if (daysSinceStart < 0)
            {
                return;
            }

            var selectedMonths = SelectedYearMonths();
            var firstDayNumber = Math.Max(
                (long)startDay.DayNumber, (long)day.DayNumber - duration + 1);
            var firstDate = DateOnly.FromDayNumber((int)firstDayNumber);
            var firstPeriod = Math.Max(
                0, ((long)firstDate.Year - startDay.Year + recurrenceInterval - 1) / recurrenceInterval);
            var lastPeriod = (day.Year - startDay.Year) / recurrenceInterval;
            if (firstPeriod > lastPeriod)
            {
                return;
            }

            var countPrefix = recurrenceCount is not null
                ? BuildYearlyCountPrefix(
                    startDay.Year, recurrenceInterval, selectedMonths, recurrenceMonthDays,
                    recurrenceYearlyWeekdays, startDay.Day, recurrenceMonths is not null,
                    recurrenceSetPositions)
                : null;
            var datesBeforeStart = CountYearlySelectedOccurrencesBefore(
                startDay.Year, selectedMonths, recurrenceMonthDays, recurrenceYearlyWeekdays,
                startDay.Day, recurrenceMonths is not null, startDay.Month, startDay.Day,
                recurrenceSetPositions);
            var candidateLimit = limit + (exceptionDates?.Count ?? 0);
            var candidateCount = 0;
            var stop = false;
            Span<int> yearlyCandidateDays = stackalloc int[366];
            Span<bool> yearlySelectedDays = stackalloc bool[366];

            for (var period = firstPeriod; period <= lastPeriod && !stop; period++)
            {
                var year = startDay.Year + period * recurrenceInterval;
                if (recurrenceSetPositions is { } selectedPositions)
                {
                    var candidateDayCount = FillYearlyCandidateDays(
                        (int)year, selectedMonths, recurrenceMonthDays, recurrenceYearlyWeekdays,
                        startDay.Day, recurrenceMonths is not null, yearlyCandidateDays);
                    SelectYearlySetPositionDays(
                        yearlyCandidateDays[..candidateDayCount], selectedPositions, yearlySelectedDays);
                }
                foreach (var month in selectedMonths)
                {
                    if (period == 0 && month < startDay.Month)
                    {
                        continue;
                    }
                    var daysInMonth = DateTime.DaysInMonth((int)year, month);
                    var matchingDays = YearlyMonthDayMask(
                        (int)year, month, startDay.Day, recurrenceMonthDays, recurrenceYearlyWeekdays,
                        recurrenceMonths is not null);
                    for (var monthDay = 1; monthDay <= daysInMonth; monthDay++)
                    {
                        if ((matchingDays & (1U << (monthDay - 1))) == 0)
                        {
                            continue;
                        }

                        var occurrenceDay = new DateOnly((int)year, month, monthDay);
                        if (recurrenceSetPositions is not null &&
                            !yearlySelectedDays[occurrenceDay.DayOfYear - 1])
                        {
                            continue;
                        }
                        if (occurrenceDay.DayNumber < firstDayNumber)
                        {
                            continue;
                        }
                        if (occurrenceDay > day)
                        {
                            stop = true;
                            break;
                        }
                        if (recurrenceUntil is { } untilDate && occurrenceDay > untilDate)
                        {
                            stop = true;
                            break;
                        }
                        if (recurrenceCount is { } count &&
                            YearlyOccurrenceCountThrough(
                                period, month, monthDay, startDay.Year, recurrenceInterval, selectedMonths,
                                recurrenceMonthDays, recurrenceYearlyWeekdays, startDay.Day,
                                recurrenceMonths is not null, recurrenceSetPositions,
                                countPrefix!, datesBeforeStart) > count)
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
    }

    internal static ICalendarRecurrenceByDay[] ParseByDays(string value)
    {
        var days = new List<ICalendarRecurrenceByDay>();
        var seen = new HashSet<ICalendarRecurrenceByDay>();
        foreach (var day in value.Split(','))
        {
            if (day.Length < 2)
            {
                throw new InvalidDataException("An iCalendar BYDAY value is invalid.");
            }

            var ordinalText = day[..^2];
            var ordinal = 0;
            if (ordinalText.Length != 0 &&
                (ordinalText[0] == '+' ||
                 !int.TryParse(ordinalText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ordinal) ||
                 ordinal is 0 or < -53 or > 53))
            {
                throw new InvalidDataException("An iCalendar BYDAY ordinal is invalid.");
            }
            var weekday = day[^2..].ToUpperInvariant() switch
            {
                "MO" => DayOfWeek.Monday,
                "TU" => DayOfWeek.Tuesday,
                "WE" => DayOfWeek.Wednesday,
                "TH" => DayOfWeek.Thursday,
                "FR" => DayOfWeek.Friday,
                "SA" => DayOfWeek.Saturday,
                "SU" => DayOfWeek.Sunday,
                _ => throw new InvalidDataException("An iCalendar BYDAY weekday is invalid.")
            };
            var parsed = new ICalendarRecurrenceByDay(weekday, ordinal);
            if (!seen.Add(parsed))
            {
                throw new InvalidDataException("An iCalendar BYDAY value is duplicated.");
            }
            days.Add(parsed);
        }
        return days.ToArray();
    }

    internal static int[] ParseMonthDays(string value)
    {
        var monthDays = new List<int>();
        var seen = new HashSet<int>();
        foreach (var day in value.Split(','))
        {
            if (!int.TryParse(day, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var monthDay) ||
                monthDay is 0 or < -31 or > 31 || !seen.Add(monthDay))
            {
                throw new InvalidDataException("An iCalendar BYMONTHDAY value is invalid.");
            }
            monthDays.Add(monthDay);
            if (monthDays.Count > 62)
            {
                throw new InvalidDataException("iCalendar BYMONTHDAY contains too many values.");
            }
        }
        return monthDays.ToArray();
    }

    internal static int[] ParseMonths(string value)
    {
        var months = new List<int>();
        var seen = new HashSet<int>();
        foreach (var month in value.Split(','))
        {
            if (!int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out var monthNumber) ||
                monthNumber is < 1 or > 12 || !seen.Add(monthNumber))
            {
                throw new InvalidDataException("A yearly BYMONTH value is invalid.");
            }
            months.Add(monthNumber);
            if (months.Count > 12)
            {
                throw new InvalidDataException("A yearly BYMONTH contains too many values.");
            }
        }
        months.Sort();
        return months.ToArray();
    }

    internal static int[] ParseSetPositions(string value)
    {
        var positions = new List<int>();
        var seen = new HashSet<int>();
        foreach (var position in value.Split(','))
        {
            if (!int.TryParse(position, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ||
                number is 0 or < -366 or > 366 || !seen.Add(number))
            {
                throw new InvalidDataException("An iCalendar BYSETPOS value is invalid.");
            }
            positions.Add(number);
            if (positions.Count > 732)
            {
                throw new InvalidDataException("iCalendar BYSETPOS contains too many values.");
            }
        }
        return positions.ToArray();
    }

    internal static bool MatchesMonthDay(int[] monthDays, DateOnly date)
    {
        var daysInMonth = DateTime.DaysInMonth(date.Year, date.Month);
        foreach (var monthDay in monthDays)
        {
            if ((monthDay > 0 ? monthDay : daysInMonth + monthDay + 1) == date.Day)
            {
                return true;
            }
        }
        return false;
    }

    internal static bool MatchesMonthWeekday(ICalendarRecurrenceByDay[] selectors, DateOnly date) =>
        (MonthWeekdayMask(date.Year, date.Month, selectors) & (1U << (date.Day - 1))) != 0;

    internal static bool MatchesYearlyWeekday(
        ICalendarRecurrenceByDay[] selectors, DateOnly date, bool byMonthSpecified)
    {
        if (byMonthSpecified)
        {
            return MatchesMonthWeekday(selectors, date);
        }

        foreach (var selector in selectors)
        {
            if (selector.Weekday == date.DayOfWeek &&
                (selector.Ordinal == 0 || MatchesYearlyOrdinal(selector, date)))
            {
                return true;
            }
        }
        return false;
    }

    private static bool MatchesYearlyOrdinal(ICalendarRecurrenceByDay selector, DateOnly date)
    {
        var daysInYear = DateTime.IsLeapYear(date.Year) ? 366 : 365;
        if (selector.Ordinal > 0)
        {
            var firstMatchingDay = 1 +
                (((int)selector.Weekday - (int)new DateOnly(date.Year, 1, 1).DayOfWeek + 7) % 7);
            return date.DayOfYear >= firstMatchingDay &&
                (date.DayOfYear - firstMatchingDay) / 7 + 1 == selector.Ordinal;
        }

        var lastMatchingDay = daysInYear -
            (((int)new DateOnly(date.Year, 12, 31).DayOfWeek - (int)selector.Weekday + 7) % 7);
        return date.DayOfYear <= lastMatchingDay &&
            -((lastMatchingDay - date.DayOfYear) / 7 + 1) == selector.Ordinal;
    }

    private static uint MonthWeekdayMask(int year, int month, ICalendarRecurrenceByDay[] selectors)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var firstWeekday = (int)new DateOnly(year, month, 1).DayOfWeek;
        var lastWeekday = (int)new DateOnly(year, month, daysInMonth).DayOfWeek;
        uint matchingDays = 0;
        foreach (var selector in selectors)
        {
            if (selector.Ordinal == 0)
            {
                var day = 1 + (((int)selector.Weekday - firstWeekday + 7) % 7);
                for (; day <= daysInMonth; day += 7)
                {
                    matchingDays |= 1U << (day - 1);
                }
                continue;
            }

            var ordinalDay = selector.Ordinal > 0
                ? 1 + (((int)selector.Weekday - firstWeekday + 7) % 7) + (selector.Ordinal - 1) * 7
                : daysInMonth - ((lastWeekday - (int)selector.Weekday + 7) % 7) +
                    (selector.Ordinal + 1) * 7;
            if (ordinalDay is >= 1 && ordinalDay <= daysInMonth)
            {
                matchingDays |= 1U << (ordinalDay - 1);
            }
        }
        return matchingDays;
    }

    private static int CountMonthlyWeekdayMatches(
        int year, int month, ICalendarRecurrenceByDay[] selectors, int firstDay, int lastDay)
    {
        var count = 0;
        var matchingDays = MonthWeekdayMask(year, month, selectors);
        for (var day = firstDay; day <= lastDay; day++)
        {
            if ((matchingDays & (1U << (day - 1))) != 0)
            {
                count++;
            }
        }
        return count;
    }

    private static int CountMonthlyCombinedMatches(
        int year, int month, int[] monthDays, ICalendarRecurrenceByDay[] weekdays, int firstDay, int lastDay)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var matchingDays = MonthDayMask(daysInMonth, monthDays) & MonthWeekdayMask(year, month, weekdays);
        var count = 0;
        for (var day = firstDay; day <= lastDay; day++)
        {
            if ((matchingDays & (1U << (day - 1))) != 0)
            {
                count++;
            }
        }
        return count;
    }

    private static uint MonthDayMask(int daysInMonth, int[] monthDays)
    {
        uint matchingDays = 0;
        foreach (var monthDay in monthDays)
        {
            var day = monthDay > 0 ? monthDay : daysInMonth + monthDay + 1;
            if (day is >= 1 && day <= daysInMonth)
            {
                matchingDays |= 1U << (day - 1);
            }
        }
        return matchingDays;
    }

    internal static uint MonthlySelectorMask(
        int year, int month, int defaultDay, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var matchingDays = monthDays is not null
            ? MonthDayMask(daysInMonth, monthDays)
            : weekdays is not null
                ? MonthWeekdayMask(year, month, weekdays)
                : 1U << (defaultDay - 1);
        return monthDays is null || weekdays is null
            ? matchingDays
            : matchingDays & MonthWeekdayMask(year, month, weekdays);
    }

    internal static int MonthlySelectorMatchCount(
        int year, int month, int defaultDay, int[]? monthDays,
        ICalendarRecurrenceByDay[]? weekdays, int firstDay, int lastDay)
    {
        var matchingDays = MonthlySelectorMask(year, month, defaultDay, monthDays, weekdays);
        var count = 0;
        for (var day = firstDay; day <= lastDay; day++)
        {
            if ((matchingDays & (1U << (day - 1))) != 0)
            {
                count++;
            }
        }
        return count;
    }

    internal static int[] BuildMonthlySelectorCountPrefix(
        long startMonthIndex, int interval, int defaultDay, int[]? monthDays,
        ICalendarRecurrenceByDay[]? weekdays)
    {
        const int gregorianCycleMonths = 4_800;
        var cycleLength = gregorianCycleMonths / GreatestCommonDivisor(interval % gregorianCycleMonths, gregorianCycleMonths);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var monthIndex = (startMonthIndex % gregorianCycleMonths + (long)period * interval) %
                gregorianCycleMonths;
            var year = (int)(monthIndex / 12) + 1;
            var month = (int)(monthIndex % 12) + 1;
            prefix[period + 1] = prefix[period] +
                MonthlySelectorMatchCount(
                    year, month, defaultDay, monthDays, weekdays, 1, DateTime.DaysInMonth(year, month));
        }
        return prefix;
    }

    internal static long MonthlySelectorOccurrenceCountThrough(
        long period, int dayOfMonth, long startMonthIndex, int interval, int defaultDay,
        int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays, int[] prefix, int daysBeforeStart)
    {
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        var countBeforePeriod = fullCycles * prefix[cycleLength] + prefix[remainder];
        var targetMonthIndex = startMonthIndex + period * interval;
        var year = (int)(targetMonthIndex / 12) + 1;
        var month = (int)(targetMonthIndex % 12) + 1;
        return countBeforePeriod +
            MonthlySelectorMatchCount(
                year, month, defaultDay, monthDays, weekdays, 1, dayOfMonth) -
            daysBeforeStart;
    }

    internal static uint MonthlySetPositionMask(uint matchingDays, int daysInMonth, int[] positions)
    {
        Span<int> occurrenceDays = stackalloc int[31];
        var occurrenceCount = 0;
        for (var day = 1; day <= daysInMonth; day++)
        {
            if ((matchingDays & (1U << (day - 1))) != 0)
            {
                occurrenceDays[occurrenceCount++] = day;
            }
        }

        uint selectedDays = 0;
        foreach (var position in positions)
        {
            var index = position > 0 ? position - 1 : occurrenceCount + position;
            if (index >= 0 && index < occurrenceCount)
            {
                selectedDays |= 1U << (occurrenceDays[index] - 1);
            }
        }
        return selectedDays;
    }

    internal static int CountMonthlySetPositionMatches(
        int year, int month, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays, int defaultDay,
        int[] positions, int firstDay, int lastDay)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var selectedDays = MonthlySetPositionMask(
            MonthlySelectorMask(year, month, defaultDay, monthDays, weekdays), daysInMonth, positions);
        var count = 0;
        for (var day = firstDay; day <= lastDay; day++)
        {
            if ((selectedDays & (1U << (day - 1))) != 0)
            {
                count++;
            }
        }
        return count;
    }

    internal static uint YearlyMonthDayMask(
        int year, int month, int defaultDay, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        bool byMonthSpecified)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        var matchingDays = monthDays is not null
            ? MonthDayMask(daysInMonth, monthDays)
            : weekdays is not null
                ? (1U << daysInMonth) - 1
                : 1U << (defaultDay - 1);
        if (weekdays is null)
        {
            return matchingDays;
        }

        var weekdayMask = byMonthSpecified || !Array.Exists(weekdays, selector => selector.Ordinal != 0)
            ? MonthWeekdayMask(year, month, weekdays)
            : YearlyWeekdayMask(year, month, weekdays);
        return matchingDays & weekdayMask;
    }

    internal static bool MatchesYearlySetPosition(
        int year, int[] months, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        int defaultDay, bool byMonthSpecified, int[] positions, DateOnly target)
    {
        Span<int> candidateDays = stackalloc int[366];
        Span<bool> selectedDays = stackalloc bool[366];
        var candidateCount = FillYearlyCandidateDays(
            year, months, monthDays, weekdays, defaultDay, byMonthSpecified, candidateDays);
        SelectYearlySetPositionDays(candidateDays[..candidateCount], positions, selectedDays);
        return selectedDays[target.DayOfYear - 1];
    }

    internal static int FillYearlyCandidateDays(
        int year, int[] months, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        int defaultDay, bool byMonthSpecified, Span<int> candidateDays)
    {
        var candidateCount = 0;
        foreach (var month in months)
        {
            var daysInMonth = DateTime.DaysInMonth(year, month);
            var matchingDays = YearlyMonthDayMask(
                year, month, defaultDay, monthDays, weekdays, byMonthSpecified);
            for (var day = 1; day <= daysInMonth; day++)
            {
                if ((matchingDays & (1U << (day - 1))) != 0)
                {
                    candidateDays[candidateCount++] = new DateOnly(year, month, day).DayOfYear;
                }
            }
        }
        return candidateCount;
    }

    internal static void SelectYearlySetPositionDays(
        ReadOnlySpan<int> candidateDays, int[] positions, Span<bool> selectedDays)
    {
        selectedDays.Clear();
        foreach (var position in positions)
        {
            var index = position > 0 ? position - 1 : candidateDays.Length + position;
            if (index >= 0 && index < candidateDays.Length)
            {
                selectedDays[candidateDays[index] - 1] = true;
            }
        }
    }

    private static int CountYearlySetPositionMatches(
        int year, int[] months, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        int defaultDay, bool byMonthSpecified, int[] positions, int firstDayOfYear, int lastDayOfYear)
    {
        if (firstDayOfYear > lastDayOfYear)
        {
            return 0;
        }

        Span<int> candidateDays = stackalloc int[366];
        Span<bool> selectedDays = stackalloc bool[366];
        var candidateCount = FillYearlyCandidateDays(
            year, months, monthDays, weekdays, defaultDay, byMonthSpecified, candidateDays);
        SelectYearlySetPositionDays(candidateDays[..candidateCount], positions, selectedDays);
        var count = 0;
        for (var dayOfYear = firstDayOfYear; dayOfYear <= lastDayOfYear; dayOfYear++)
        {
            if (selectedDays[dayOfYear - 1])
            {
                count++;
            }
        }
        return count;
    }

    private static uint YearlyWeekdayMask(int year, int month, ICalendarRecurrenceByDay[] selectors)
    {
        var daysInMonth = DateTime.DaysInMonth(year, month);
        uint matchingDays = 0;
        for (var day = 1; day <= daysInMonth; day++)
        {
            if (MatchesYearlyWeekday(selectors, new DateOnly(year, month, day), byMonthSpecified: false))
            {
                matchingDays |= 1U << (day - 1);
            }
        }
        return matchingDays;
    }

    private static int CountYearlyMonthMatches(
        int year, int month, int defaultDay, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        bool byMonthSpecified, int firstDay, int lastDay)
    {
        var matchingDays = YearlyMonthDayMask(
            year, month, defaultDay, monthDays, weekdays, byMonthSpecified);
        var count = 0;
        for (var day = firstDay; day <= lastDay; day++)
        {
            if ((matchingDays & (1U << (day - 1))) != 0)
            {
                count++;
            }
        }
        return count;
    }

    internal static int CountMonthDayMatches(
        int daysInMonth, int[] monthDays, int firstDay, int lastDay)
    {
        var matchingDays = MonthDayMask(daysInMonth, monthDays);
        var count = 0;
        for (var day = firstDay; day <= lastDay; day++)
        {
            if ((matchingDays & (1U << (day - 1))) != 0)
            {
                count++;
            }
        }
        return count;
    }

    internal static long WeeklyOccurrenceCountThrough(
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

    internal static int CountWeekdays(byte weekdayMask, int firstOffset, int lastOffset)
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

    internal static int MondayOffset(DayOfWeek day) => ((int)day + 6) % 7;

    internal static byte WeekdayBitForMondayOffset(int offset) => (byte)(1 << ((offset + 1) % 7));

    internal static byte WeekdayBit(DayOfWeek day) => (byte)(1 << (int)day);

    internal static long MonthIndex(DateOnly day) => (long)(day.Year - 1) * 12 + day.Month - 1;

    internal static int[] BuildMonthlyCountPrefix(long startMonthIndex, int interval, int dayOfMonth)
    {
        // The Gregorian month pattern repeats every 400 years, so COUNT can skip invalid dates arithmetically.
        const int gregorianCycleMonths = 4_800;
        var cycleLength = gregorianCycleMonths / GreatestCommonDivisor(interval % gregorianCycleMonths, gregorianCycleMonths);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var monthIndex = (startMonthIndex % gregorianCycleMonths + (long)period * interval) % gregorianCycleMonths;
            var year = (int)(monthIndex / 12) + 1;
            var month = (int)(monthIndex % 12) + 1;
            prefix[period + 1] = prefix[period] +
                (DateTime.DaysInMonth(year, month) >= dayOfMonth ? 1 : 0);
        }
        return prefix;
    }

    internal static long MonthlyOccurrenceCountThrough(long period, int dayOfMonth, int[]? prefix)
    {
        if (dayOfMonth <= 28)
        {
            return period + 1;
        }
        if (prefix is null)
        {
            throw new InvalidOperationException("The monthly recurrence count index is unavailable.");
        }
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        return fullCycles * prefix[cycleLength] + prefix[remainder + 1];
    }

    internal static int[] BuildMonthlyMonthDayCountPrefix(
        long startMonthIndex, int interval, int[] monthDays)
    {
        const int gregorianCycleMonths = 4_800;
        var cycleLength = gregorianCycleMonths / GreatestCommonDivisor(interval % gregorianCycleMonths, gregorianCycleMonths);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var monthIndex = (startMonthIndex % gregorianCycleMonths + (long)period * interval) %
                gregorianCycleMonths;
            var year = (int)(monthIndex / 12) + 1;
            var month = (int)(monthIndex % 12) + 1;
            var daysInMonth = DateTime.DaysInMonth(year, month);
            prefix[period + 1] = prefix[period] +
                CountMonthDayMatches(daysInMonth, monthDays, 1, daysInMonth);
        }
        return prefix;
    }

    internal static long MonthlyMonthDayOccurrenceCountThrough(
        long period, int dayOfMonth, long startMonthIndex, int interval, int[] monthDays, int[] prefix,
        int daysBeforeStart)
    {
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        var countBeforePeriod = fullCycles * prefix[cycleLength] + prefix[remainder];
        var targetMonthIndex = startMonthIndex + period * interval;
        var year = (int)(targetMonthIndex / 12) + 1;
        var month = (int)(targetMonthIndex % 12) + 1;
        var daysInMonth = DateTime.DaysInMonth(year, month);
        return countBeforePeriod +
            CountMonthDayMatches(daysInMonth, monthDays, 1, dayOfMonth) -
            daysBeforeStart;
    }

    internal static int[] BuildMonthlySetPositionCountPrefix(
        long startMonthIndex, int interval, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        int defaultDay, int[] positions)
    {
        const int gregorianCycleMonths = 4_800;
        var cycleLength = gregorianCycleMonths / GreatestCommonDivisor(interval % gregorianCycleMonths, gregorianCycleMonths);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var monthIndex = (startMonthIndex % gregorianCycleMonths + (long)period * interval) %
                gregorianCycleMonths;
            var year = (int)(monthIndex / 12) + 1;
            var month = (int)(monthIndex % 12) + 1;
            prefix[period + 1] = prefix[period] +
                CountMonthlySetPositionMatches(
                    year, month, monthDays, weekdays, defaultDay, positions, 1, DateTime.DaysInMonth(year, month));
        }
        return prefix;
    }

    internal static long MonthlySetPositionOccurrenceCountThrough(
        long period, int dayOfMonth, long startMonthIndex, int interval, int[]? monthDays,
        ICalendarRecurrenceByDay[]? weekdays, int defaultDay, int[] positions, int[] prefix,
        int daysBeforeStart)
    {
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        var countBeforePeriod = fullCycles * prefix[cycleLength] + prefix[remainder];
        var targetMonthIndex = startMonthIndex + period * interval;
        var year = (int)(targetMonthIndex / 12) + 1;
        var month = (int)(targetMonthIndex % 12) + 1;
        return countBeforePeriod +
            CountMonthlySetPositionMatches(
                year, month, monthDays, weekdays, defaultDay, positions, 1, dayOfMonth) -
            daysBeforeStart;
    }

    private static int[] BuildMonthlyWeekdayCountPrefix(
        long startMonthIndex, int interval, ICalendarRecurrenceByDay[] weekdays)
    {
        // The Gregorian calendar and its weekday layout repeat every 4,800 months.
        const int gregorianCycleMonths = 4_800;
        var cycleLength = gregorianCycleMonths / GreatestCommonDivisor(interval % gregorianCycleMonths, gregorianCycleMonths);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var monthIndex = (startMonthIndex % gregorianCycleMonths + (long)period * interval) %
                gregorianCycleMonths;
            var year = (int)(monthIndex / 12) + 1;
            var month = (int)(monthIndex % 12) + 1;
            prefix[period + 1] = prefix[period] +
                CountMonthlyWeekdayMatches(year, month, weekdays, 1, DateTime.DaysInMonth(year, month));
        }
        return prefix;
    }

    private static long MonthlyWeekdayOccurrenceCountThrough(
        long period, int dayOfMonth, long startMonthIndex, int interval,
        ICalendarRecurrenceByDay[] weekdays, int[] prefix, int daysBeforeStart)
    {
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        var countBeforePeriod = fullCycles * prefix[cycleLength] + prefix[remainder];
        var targetMonthIndex = startMonthIndex + period * interval;
        var year = (int)(targetMonthIndex / 12) + 1;
        var month = (int)(targetMonthIndex % 12) + 1;
        return countBeforePeriod +
            CountMonthlyWeekdayMatches(year, month, weekdays, 1, dayOfMonth) -
            daysBeforeStart;
    }

    private static int[] BuildMonthlyCombinedCountPrefix(
        long startMonthIndex, int interval, int[] monthDays, ICalendarRecurrenceByDay[] weekdays)
    {
        const int gregorianCycleMonths = 4_800;
        var cycleLength = gregorianCycleMonths / GreatestCommonDivisor(interval % gregorianCycleMonths, gregorianCycleMonths);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var monthIndex = (startMonthIndex % gregorianCycleMonths + (long)period * interval) %
                gregorianCycleMonths;
            var year = (int)(monthIndex / 12) + 1;
            var month = (int)(monthIndex % 12) + 1;
            prefix[period + 1] = prefix[period] +
                CountMonthlyCombinedMatches(
                    year, month, monthDays, weekdays, 1, DateTime.DaysInMonth(year, month));
        }
        return prefix;
    }

    private static long MonthlyCombinedOccurrenceCountThrough(
        long period, int dayOfMonth, long startMonthIndex, int interval, int[] monthDays,
        ICalendarRecurrenceByDay[] weekdays, int[] prefix, int daysBeforeStart)
    {
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        var countBeforePeriod = fullCycles * prefix[cycleLength] + prefix[remainder];
        var targetMonthIndex = startMonthIndex + period * interval;
        var year = (int)(targetMonthIndex / 12) + 1;
        var month = (int)(targetMonthIndex % 12) + 1;
        return countBeforePeriod +
            CountMonthlyCombinedMatches(year, month, monthDays, weekdays, 1, dayOfMonth) -
            daysBeforeStart;
    }

    internal static int[] BuildYearlyCountPrefix(
        int startYear, int interval, int[] months, int[]? monthDays,
        ICalendarRecurrenceByDay[]? weekdays, int defaultDay, bool byMonthSpecified, int[]? positions)
    {
        const int gregorianCycleYears = 400;
        var cycleLength = gregorianCycleYears / GreatestCommonDivisor(interval % gregorianCycleYears, gregorianCycleYears);
        var prefix = new int[cycleLength + 1];
        for (var period = 0; period < cycleLength; period++)
        {
            var year = ((startYear - 1) % gregorianCycleYears + (long)period * interval) %
                gregorianCycleYears + 1;
            int matchesInYear;
            if (positions is not null)
            {
                matchesInYear = CountYearlySetPositionMatches(
                    (int)year, months, monthDays, weekdays, defaultDay, byMonthSpecified,
                    positions, 1, DateTime.IsLeapYear((int)year) ? 366 : 365);
            }
            else
            {
                matchesInYear = 0;
                foreach (var month in months)
                {
                    var daysInMonth = DateTime.DaysInMonth((int)year, month);
                    matchesInYear += CountYearlyMonthMatches(
                        (int)year, month, defaultDay, monthDays, weekdays, byMonthSpecified, 1, daysInMonth);
                }
            }
            prefix[period + 1] = prefix[period] + matchesInYear;
        }
        return prefix;
    }

    internal static int CountYearlySelectedOccurrencesBefore(
        int year, int[] months, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        int defaultDay, bool byMonthSpecified, int month, int day, int[]? positions)
    {
        if (positions is not null)
        {
            var lastDayOfYear = new DateOnly(year, month, day).DayOfYear - 1;
            return CountYearlySetPositionMatches(
                year, months, monthDays, weekdays, defaultDay, byMonthSpecified,
                positions, 1, lastDayOfYear);
        }

        var count = 0;
        foreach (var selectedMonth in months)
        {
            if (selectedMonth > month)
            {
                break;
            }
            count += selectedMonth == month
                ? CountYearlyMonthMatches(
                    year, selectedMonth, defaultDay, monthDays, weekdays, byMonthSpecified, 1, day - 1)
                : CountYearlyMonthMatches(
                    year, selectedMonth, defaultDay, monthDays, weekdays, byMonthSpecified, 1,
                    DateTime.DaysInMonth(year, selectedMonth));
        }
        return count;
    }

    private static int CountYearlySelectedOccurrencesThrough(
        int year, int[] months, int[]? monthDays, ICalendarRecurrenceByDay[]? weekdays,
        int defaultDay, bool byMonthSpecified, int month, int day, int[]? positions)
    {
        if (positions is not null)
        {
            var lastDayOfYear = new DateOnly(year, month, day).DayOfYear;
            return CountYearlySetPositionMatches(
                year, months, monthDays, weekdays, defaultDay, byMonthSpecified,
                positions, 1, lastDayOfYear);
        }

        var count = 0;
        foreach (var selectedMonth in months)
        {
            if (selectedMonth > month)
            {
                break;
            }
            count += selectedMonth == month
                ? CountYearlyMonthMatches(
                    year, selectedMonth, defaultDay, monthDays, weekdays, byMonthSpecified, 1, day)
                : CountYearlyMonthMatches(
                    year, selectedMonth, defaultDay, monthDays, weekdays, byMonthSpecified, 1,
                    DateTime.DaysInMonth(year, selectedMonth));
        }
        return count;
    }

    internal static long YearlyOccurrenceCountThrough(
        long period, int month, int day, int startYear, int interval, int[] months, int[]? monthDays,
        ICalendarRecurrenceByDay[]? weekdays, int defaultDay, bool byMonthSpecified, int[]? positions, int[] prefix,
        int datesBeforeStart)
    {
        var cycleLength = prefix.Length - 1;
        var fullCycles = period / cycleLength;
        var remainder = (int)(period % cycleLength);
        var countBeforeYear = fullCycles * prefix[cycleLength] + prefix[remainder];
        var targetYear = (int)(startYear + period * interval);
        return countBeforeYear +
            CountYearlySelectedOccurrencesThrough(
                targetYear, months, monthDays, weekdays, defaultDay, byMonthSpecified, month, day, positions) -
            datesBeforeStart;
    }

    private static int GreatestCommonDivisor(int left, int right)
    {
        while (right != 0)
        {
            var remainder = left % right;
            left = right;
            right = remainder;
        }
        return left;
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
