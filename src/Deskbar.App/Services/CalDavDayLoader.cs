using System.Globalization;
using Deskbar.Core;

namespace Deskbar.Services;

internal sealed class CalDavDayLoader(
    Func<CalDavAccount, DateOnly, TimeZoneInfo, CancellationToken, Task<IReadOnlyList<CalDavDayEvent>>> query)
{
    private const int MaxEvents = 2_000;
    private const int MaxDisplayCharacters = 1_000_000;

    public async Task<IReadOnlyList<string>> LoadAsync(
        IReadOnlyList<CalDavAccount> accounts, DateOnly day, TimeZoneInfo timeZone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(timeZone);
        var items = new List<(bool IsTimed, DateTime Start, string Text)>();
        var characters = 0;
        foreach (var account in accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var events = await query(account, day, timeZone, cancellationToken).ConfigureAwait(false);
            foreach (var item in events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (items.Count == MaxEvents)
                {
                    throw new InvalidDataException("The selected day contains too many events.");
                }

                var interval = item.BaseInterval;
                var title = string.IsNullOrWhiteSpace(interval.Fields.SummaryText)
                    ? "(Ohne Titel)" : interval.Fields.SummaryText;
                var time = interval.Kind switch
                {
                    ICalendarDateTimeKind.Date => "Ganztägig",
                    ICalendarDateTimeKind.Utc => FormatTime(interval, timeZone),
                    _ => throw new InvalidDataException("The selected day contains an unresolved event time.")
                };
                var text = $"{time} · {title} ({account.Name})";
                if (text.Length > MaxDisplayCharacters - characters)
                {
                    throw new InvalidDataException("The selected day's event text exceeds the display limit.");
                }
                characters += text.Length;
                items.Add((interval.Kind != ICalendarDateTimeKind.Date,
                    interval.Kind == ICalendarDateTimeKind.Date ? DateTime.MinValue : interval.Start, text));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var sorted = items.OrderBy(item => item.IsTimed).ThenBy(item => item.Start)
            .Select(item => item.Text).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        return sorted;
    }

    private static string FormatTime(ICalendarEventBaseInterval interval, TimeZoneInfo timeZone)
    {
        var start = ToLocal(interval.Start, timeZone).ToString("g", CultureInfo.CurrentCulture);
        return interval.IsInstant
            ? start
            : $"{start} – {ToLocal(interval.EndExclusive, timeZone).ToString("g", CultureInfo.CurrentCulture)}";
    }

    private static DateTimeOffset ToLocal(DateTime utc, TimeZoneInfo timeZone)
    {
        if (utc.Kind != DateTimeKind.Utc)
        {
            throw new InvalidDataException("An event marked UTC has no UTC timestamp.");
        }
        return new DateTimeOffset(utc).ToOffset(timeZone.GetUtcOffset(utc));
    }
}
