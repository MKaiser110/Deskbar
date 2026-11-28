using System.ComponentModel;
using System.Globalization;
using System.Xml;
using Deskbar.Core;

namespace Deskbar.Services;

internal sealed class CalDavDayAccountException(int accountNumber, string accountName, Exception innerException)
    : Exception("A CalDAV account query failed.", innerException)
{
    public int AccountNumber { get; } = accountNumber;
    public string AccountName { get; } = accountName;
}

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
        var accountNumber = 0;
        foreach (var account in accounts)
        {
            accountNumber++;
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<CalDavDayEvent> events;
            try
            {
                events = await query(account, day, timeZone, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is HttpRequestException or NotSupportedException or InvalidDataException or IOException or XmlException or
                    Win32Exception or CalDavCredentialMissingException ||
                exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new CalDavDayAccountException(accountNumber, account.Name, exception);
            }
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
                    ICalendarDateTimeKind.Date when item.IsRecurring =>
                        $"Ganztägig (Beginn: {interval.Start.ToString("d", CultureInfo.CurrentCulture)})",
                    ICalendarDateTimeKind.Date => "Ganztägig",
                    ICalendarDateTimeKind.Utc => FormatTime(interval, timeZone),
                    _ => throw new InvalidDataException("The selected day contains an unresolved event time.")
                };
                var text = $"{time} · {title} ({account.Name})";
                if (!string.IsNullOrWhiteSpace(interval.Fields.LocationText))
                {
                    text += $"\nOrt: {interval.Fields.LocationText}";
                }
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
        var start = FormatEndpoint(interval.Start, timeZone);
        return interval.IsInstant
            ? start
            : $"{start} – {FormatEndpoint(interval.EndExclusive, timeZone)}";
    }

    private static string FormatEndpoint(DateTime utc, TimeZoneInfo timeZone)
    {
        var local = ToLocal(utc, timeZone);
        var text = local.ToString("g", CultureInfo.CurrentCulture);
        return timeZone.IsAmbiguousTime(local.DateTime)
            ? $"{text} (UTC{local.ToString("zzz", CultureInfo.InvariantCulture)})"
            : text;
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
