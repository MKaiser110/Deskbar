using Deskbar.Core;

namespace Deskbar.Services;

internal sealed record CalDavDayEvent(string ResourceHref, ICalendarEventBaseInterval BaseInterval, bool IsRecurring = false);

internal sealed class CalDavDayQuery(Func<Guid, Uri, CalDavCalendarClient> createClient)
{
    private const int MaxEvents = 2_000;

    public async Task<IReadOnlyList<CalDavDayEvent>> QueryAsync(
        CalDavAccount account, DateOnly day, TimeZoneInfo timeZone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(timeZone);
        cancellationToken.ThrowIfCancellationRequested();
        var id = account.Id;
        var collection = CalDavCollectionUri.Validate(new Uri(account.CollectionUrl, UriKind.RelativeOrAbsolute));
        var localStart = day.ToDateTime(TimeOnly.MinValue);
        var localEnd = localStart.AddDays(1);
        var utcStart = DayBoundary(localStart, timeZone);
        var utcEnd = DayBoundary(localEnd, timeZone);
        if (utcEnd <= utcStart)
        {
            throw new InvalidOperationException("The selected time zone produces an invalid day range.");
        }

        return await Task.Run(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var client = createClient(id, collection);
            cancellationToken.ThrowIfCancellationRequested();
            var resources = await client.QueryMonthCandidatesAsync(day, timeZone, cancellationToken).ConfigureAwait(false);
            var results = new List<CalDavDayEvent>();
            foreach (var resource in resources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RejectSchedulingMethod(resource.CalendarData);
                foreach (var fields in resource.ReadEventFields())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var rule = ReadRecurrence(fields);
                    ICalendarEventBaseInterval? interval = null;
                    ICalendarDateRecurrence? recurrence = null;
                    ICalendarUtcDateTimeRecurrence? timedRecurrence = null;
                    IReadOnlySet<DateOnly>? exceptionDates = null;
                    IReadOnlySet<DateOnly>? additionalDates = null;
                    IReadOnlySet<DateTime>? timedExceptionDates = null;
                    IReadOnlySet<DateTime>? timedAdditionalDates = null;
                    if (rule is not null)
                    {
                        if (fields.Start is { Kind: ICalendarDateTimeKind.Date })
                        {
                            recurrence = ICalendarDateRecurrence.Parse(rule);
                            interval = ICalendarEventBaseInterval.Create(fields, timeZone);
                            exceptionDates = ICalendarDateRecurrence.ReadDates(fields, "EXDATE", cancellationToken);
                            additionalDates = ICalendarDateRecurrence.ReadDates(fields, "RDATE", cancellationToken);
                        }
                        else if (fields.Start is { Kind: ICalendarDateTimeKind.Utc } &&
                                 fields.End is not { Kind: not ICalendarDateTimeKind.Utc })
                        {
                            timedRecurrence = ICalendarUtcDateTimeRecurrence.Parse(rule);
                            interval = ICalendarEventBaseInterval.Create(fields);
                            timedExceptionDates = ICalendarUtcDateTimeRecurrence.ReadDates(
                                fields, "EXDATE", cancellationToken);
                            timedAdditionalDates = ICalendarUtcDateTimeRecurrence.ReadDates(
                                fields, "RDATE", cancellationToken);
                        }
                        else
                        {
                            throw new NotSupportedException(
                                "Only supported all-day rules and daily UTC timed recurrence are supported.");
                        }
                    }
                    if (IsCancelledOrRejectUnsupported(fields, rule is not null))
                    {
                        continue;
                    }
                    interval ??= ICalendarEventBaseInterval.Create(fields, timeZone);
                    if (recurrence is { } dateRecurrence)
                    {
                        foreach (var occurrence in dateRecurrence.OnDay(interval, day, MaxEvents - results.Count,
                                     cancellationToken, exceptionDates, additionalDates))
                        {
                            results.Add(new CalDavDayEvent(resource.Href, occurrence, IsRecurring: true));
                        }
                        continue;
                    }
                    if (timedRecurrence is { } utcRecurrence)
                    {
                        foreach (var occurrence in utcRecurrence.OnRange(interval, utcStart, utcEnd,
                                     MaxEvents - results.Count, cancellationToken, timedExceptionDates,
                                     timedAdditionalDates))
                        {
                            results.Add(new CalDavDayEvent(resource.Href, occurrence, IsRecurring: true));
                        }
                        continue;
                    }
                    var included = interval.Kind == ICalendarDateTimeKind.Date
                        ? interval.Start < localEnd && interval.EndExclusive > localStart
                        : interval.IsInstant
                            ? interval.Start >= utcStart && interval.Start < utcEnd
                            : interval.Start < utcEnd && interval.EndExclusive > utcStart;
                    if (included)
                    {
                        if (results.Count == MaxEvents)
                        {
                            throw new InvalidDataException("The selected day contains too many events.");
                        }
                        results.Add(new CalDavDayEvent(resource.Href, interval));
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return (IReadOnlyList<CalDavDayEvent>)results;
        }).ConfigureAwait(false);
    }

    private static ICalendarSourceProperty? ReadRecurrence(ICalendarEventFields fields)
    {
        ICalendarSourceProperty? rule = null;
        foreach (var property in fields.Source.Properties)
        {
            if (property.Name.Equals("RRULE", StringComparison.OrdinalIgnoreCase))
            {
                if (rule is not null)
                {
                    throw new InvalidDataException("An iCalendar event has duplicate RRULE properties.");
                }
                rule = property;
            }
        }
        return rule;
    }

    private static DateTime DayBoundary(DateTime local, TimeZoneInfo zone)
    {
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
        {
            throw new NotSupportedException("The selected time zone has an invalid or ambiguous day boundary.");
        }
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    private static void RejectSchedulingMethod(string data)
    {
        var depth = 0;
        foreach (var line in ICalendarEventPreflight.Unfold(data))
        {
            var (name, _, _) = ICalendarEventPreflight.ReadContentLine(line);
            if (name.Equals("BEGIN", StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (name.Equals("END", StringComparison.OrdinalIgnoreCase))
            {
                depth--;
            }
            else if (depth == 1 && name.Equals("METHOD", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("iCalendar scheduling messages are not supported.");
            }
        }
    }

    private static bool IsCancelledOrRejectUnsupported(ICalendarEventFields fields, bool allowDateLists)
    {
        string? status = null;
        foreach (var property in fields.Source.Properties)
        {
            if ((!allowDateLists && (property.Name.Equals("RDATE", StringComparison.OrdinalIgnoreCase) ||
                                     property.Name.Equals("EXDATE", StringComparison.OrdinalIgnoreCase))) ||
                property.Name.Equals("EXRULE", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("RECURRENCE-ID", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("Recurring iCalendar events are not supported.");
            }
            if (property.Name.Equals("STATUS", StringComparison.OrdinalIgnoreCase))
            {
                if (status is not null)
                {
                    throw new InvalidDataException("An iCalendar event has duplicate STATUS properties.");
                }
                string? valueType = null;
                foreach (var (name, value, multiple) in ICalendarParameters.Read(property.Parameters))
                {
                    if (name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
                    {
                        if (valueType is not null || multiple)
                        {
                            throw new InvalidDataException("Invalid or duplicate iCalendar STATUS VALUE parameter.");
                        }
                        valueType = value;
                    }
                }
                if (valueType is not null && !valueType.Equals("TEXT", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Unsupported iCalendar STATUS value type.");
                }
                status = property.Value;
            }
        }
        if (status is null || status.Equals("CONFIRMED", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("TENTATIVE", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (status.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        throw new InvalidDataException("An iCalendar event has an invalid STATUS.");
    }
}
