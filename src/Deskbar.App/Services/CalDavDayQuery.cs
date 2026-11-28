using Deskbar.Core;

namespace Deskbar.Services;

internal sealed record CalDavDayEvent(string ResourceHref, ICalendarEventBaseInterval BaseInterval);

internal sealed class CalDavDayQuery(Func<Guid, Uri, CalDavCalendarClient> createClient)
{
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
                    if (IsCancelledOrRejectUnsupported(fields))
                    {
                        continue;
                    }
                    var interval = ICalendarEventBaseInterval.Create(fields, timeZone);
                    var included = interval.Kind == ICalendarDateTimeKind.Date
                        ? interval.Start < localEnd && interval.EndExclusive > localStart
                        : interval.IsInstant
                            ? interval.Start >= utcStart && interval.Start < utcEnd
                            : interval.Start < utcEnd && interval.EndExclusive > utcStart;
                    if (included)
                    {
                        results.Add(new CalDavDayEvent(resource.Href, interval));
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return (IReadOnlyList<CalDavDayEvent>)results;
        }).ConfigureAwait(false);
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

    private static bool IsCancelledOrRejectUnsupported(ICalendarEventFields fields)
    {
        string? status = null;
        foreach (var property in fields.Source.Properties)
        {
            if (property.Name.Equals("RRULE", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("RDATE", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("EXDATE", StringComparison.OrdinalIgnoreCase) ||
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
