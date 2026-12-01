using System.Globalization;

namespace Deskbar.Services;

internal readonly record struct ICalendarUtcDateTimeRecurrence(
    int Interval,
    ICalendarDateRecurrenceFrequency Frequency,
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
            _ => (ICalendarDateRecurrenceFrequency?)null
        };
        if (recurrenceFrequency is null)
        {
            throw new NotSupportedException("Only daily and weekly UTC recurrence is supported for timed events.");
        }
        if (count is not null && untilUtc is not null)
        {
            throw new InvalidDataException("An iCalendar recurrence cannot use both COUNT and UNTIL.");
        }

        var intervalDays = interval ?? 1;
        var daysPerPeriod = recurrenceFrequency == ICalendarDateRecurrenceFrequency.Weekly ? 7 : 1;
        if (intervalDays > DateTime.MaxValue.Ticks / TimeSpan.TicksPerDay / daysPerPeriod)
        {
            throw new InvalidDataException("The recurrence interval exceeds the supported date range.");
        }

        return new ICalendarUtcDateTimeRecurrence(intervalDays, recurrenceFrequency.Value, count, untilUtc);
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
        var daysPerPeriod = Frequency switch
        {
            ICalendarDateRecurrenceFrequency.Daily => 1L,
            ICalendarDateRecurrenceFrequency.Weekly => 7L,
            _ => throw new NotSupportedException("Only daily and weekly UTC recurrence is supported for timed events.")
        };
        if (Interval <= 0 ||
            Interval > DateTime.MaxValue.Ticks / TimeSpan.TicksPerDay / daysPerPeriod)
        {
            throw new InvalidDataException("The recurrence interval exceeds the supported date range.");
        }
        var stepTicks = Interval * daysPerPeriod * TimeSpan.TicksPerDay;
        var rangeStartTicks = rangeStartUtc.Ticks;
        var rangeEndTicks = rangeEndUtc.Ticks;
        if (UntilUtc is { } untilUtc && untilUtc < baseInterval.Start)
        {
            throw new InvalidDataException("A timed recurrence UNTIL precedes DTSTART.");
        }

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

        var result = new List<ICalendarEventBaseInterval>();
        var includedStarts = new HashSet<DateTime>();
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
