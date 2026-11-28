using System.Globalization;
using System.Net;
using System.Xml;
using Deskbar.Core;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavDayLoaderTests
{
    [Fact]
    public async Task LoadsAllAccountsAndFormatsLocalTimesWithoutLosingSameTimeEvents()
    {
        var first = Account("First");
        var second = Account("Second");
        var allDay = Event("a", "DTSTART;VALUE=DATE:20260301\nSUMMARY:Holiday\n");
        var timed = Event("b", "DTSTART:20260301T120000Z\nDTEND:20260301T130000Z\nSUMMARY:Meeting\n");
        var instant = Event("c", "DTSTART:20260301T120000Z\n");
        var called = new List<Guid>();
        var loader = new CalDavDayLoader((account, _, _, _) =>
        {
            called.Add(account.Id);
            IReadOnlyList<CalDavDayEvent> events = account.Id == first.Id ? [allDay, timed] : [instant];
            return Task.FromResult(events);
        });
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

        var items = await loader.LoadAsync([first, second], new DateOnly(2026, 3, 1), zone, CancellationToken.None);

        Assert.Equal([first.Id, second.Id], called);
        Assert.Equal(3, items.Count);
        Assert.Equal("Ganztägig · Holiday (First)", items[0]);
        var start = new DateTimeOffset(2026, 3, 1, 14, 0, 0, TimeSpan.FromHours(2)).ToString("g", CultureInfo.CurrentCulture);
        var end = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.FromHours(2)).ToString("g", CultureInfo.CurrentCulture);
        Assert.Equal($"{start} – {end} · Meeting (First)", items[1]);
        Assert.Equal($"{start} · (Ohne Titel) (Second)", items[2]);
    }

    [Fact]
    public async Task DisplaysDecodedLocationOnlyWhenPresent()
    {
        var located = Event("a", "DTSTART;VALUE=DATE:20260301\nSUMMARY:Meeting\nLOCATION:Bau A\\, Raum 2\\nEingang West\n");
        var empty = Event("b", "DTSTART;VALUE=DATE:20260301\nSUMMARY:Other\nLOCATION: \n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([located, empty]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1),
            TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal("Ganztägig · Meeting (First)\nOrt: Bau A, Raum 2\nEingang West", items[0]);
        Assert.Equal("Ganztägig · Other (First)", items[1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task LocationTextCountsTowardDisplayLimit(int excess)
    {
        var prefix = "Ganztägig · (Ohne Titel) (First)\nOrt: ";
        var location = new string('a', 1_000_000 - prefix.Length + excess);
        var item = Event("a", "DTSTART;VALUE=DATE:20260301\nLOCATION:" + location + "\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item]));

        if (excess == 0)
        {
            var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1),
                TimeZoneInfo.Utc, CancellationToken.None);
            Assert.Equal(1_000_000, Assert.Single(items).Length);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));
        }
    }

    [Fact]
    public async Task SortsAllDayFirstThenChronologicallyAcrossAccountsWithStableTies()
    {
        var first = Account("First");
        var second = Account("Second");
        var loader = new CalDavDayLoader((account, _, _, _) =>
        {
            IReadOnlyList<CalDavDayEvent> events = account.Id == first.Id
                ? [Event("late", "DTSTART:20260301T150000Z\nSUMMARY:Late\n"),
                    Event("tie-a", "DTSTART:20260301T120000Z\nSUMMARY:Tie A\n"),
                    Event("all-a", "DTSTART;VALUE=DATE:20260228\nDURATION:P2D\nSUMMARY:All A\n")]
                : [Event("early", "DTSTART:20260301T090000Z\nSUMMARY:Early\n"),
                    Event("all-b", "DTSTART;VALUE=DATE:20260301\nSUMMARY:All B\n"),
                    Event("tie-b", "DTSTART:20260301T120000Z\nSUMMARY:Tie B\n")];
            return Task.FromResult(events);
        });

        var items = await loader.LoadAsync([first, second], new DateOnly(2026, 3, 1),
            TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(["All A", "All B", "Early", "Tie A", "Tie B", "Late"],
            items.Select(item => item.Split(" · ")[1].Split(" (")[0]));
    }

    [Fact]
    public async Task SortsAmbiguousAutumnTimesByInstantNotDisplayedClock()
    {
        var first = Event("later", "DTSTART:20261025T011000Z\nSUMMARY:Later\n");
        var second = Event("earlier", "DTSTART:20261025T005000Z\nSUMMARY:Earlier\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([first, second]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 10, 25), DstZone(), CancellationToken.None);

        Assert.Contains(" · Earlier ", items[0]);
        Assert.Contains(" · Later ", items[1]);
    }

    [Fact]
    public async Task DistinguishesBothOccurrencesOfAnAmbiguousInstant()
    {
        var first = Event("a", "DTSTART:20261025T003000Z\nSUMMARY:Earlier\n");
        var second = Event("b", "DTSTART:20261025T013000Z\nSUMMARY:Later\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([first, second]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 10, 25), DstZone(), CancellationToken.None);

        var time = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(2)).ToString("g", CultureInfo.CurrentCulture);
        Assert.Equal($"{time} (UTC+02:00) · Earlier (First)", items[0]);
        Assert.Equal($"{time} (UTC+01:00) · Later (First)", items[1]);
    }

    [Fact]
    public async Task ShowsOffsetForEachAmbiguousEndpointAcrossFallTransition()
    {
        var item = Event("a", "DTSTART:20261025T003000Z\nDTEND:20261025T013000Z\nSUMMARY:Meeting\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 10, 25), DstZone(), CancellationToken.None);

        var time = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(2)).ToString("g", CultureInfo.CurrentCulture);
        Assert.Equal($"{time} (UTC+02:00) – {time} (UTC+01:00) · Meeting (First)", Assert.Single(items));
    }

    [Fact]
    public async Task ShowsNegativeOffsetsForAmbiguousTimes()
    {
        var item = Event("a", "DTSTART:20261025T063000Z\nDTEND:20261025T073000Z\nSUMMARY:Meeting\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 10, 25), DstZone(-5), CancellationToken.None);

        var time = new DateTimeOffset(2026, 10, 25, 2, 30, 0, TimeSpan.FromHours(-4)).ToString("g", CultureInfo.CurrentCulture);
        Assert.Equal($"{time} (UTC-04:00) – {time} (UTC-05:00) · Meeting (First)", Assert.Single(items));
    }

    [Fact]
    public async Task AccountFailureDoesNotReturnPartialEvents()
    {
        var first = Account("First");
        var second = Account("Second");
        var item = Event("a", "DTSTART:20260301T120000Z\n");
        var failure = new HttpRequestException("private server detail", null, HttpStatusCode.Unauthorized);
        var loader = new CalDavDayLoader((account, _, _, _) => account.Id == first.Id
            ? Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item])
            : Task.FromException<IReadOnlyList<CalDavDayEvent>>(failure));

        var error = await Assert.ThrowsAsync<CalDavDayAccountException>(() =>
            loader.LoadAsync([first, second], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal(2, error.AccountNumber);
        Assert.Equal("Second", error.AccountName);
        Assert.Same(failure, error.InnerException);
        Assert.Equal("Konto 2 („Second“): Der Server hat die Anmeldung abgelehnt.",
            IslandWindow.FormatCalendarLoadError(error));
    }

    [Fact]
    public async Task QueryTimeoutIsReportedForItsAccountWithoutExposingExceptionDetails()
    {
        var loader = new CalDavDayLoader((_, _, _, _) =>
            Task.FromException<IReadOnlyList<CalDavDayEvent>>(new OperationCanceledException("private detail")));

        var error = await Assert.ThrowsAsync<CalDavDayAccountException>(() =>
            loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal("Konto 1 („First“): Die Kalenderabfrage hat das Zeitlimit überschritten.",
            IslandWindow.FormatCalendarLoadError(error));
    }

    [Fact]
    public async Task UserCancellationDuringQueryRemainsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var loader = new CalDavDayLoader((_, _, _, token) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<IReadOnlyList<CalDavDayEvent>>(token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, cancellation.Token));
    }

    [Fact]
    public async Task UnsupportedCalendarDataIsAttributedToTheFailingAccount()
    {
        var loader = new CalDavDayLoader((_, _, _, _) =>
            Task.FromException<IReadOnlyList<CalDavDayEvent>>(new NotSupportedException("private event detail")));

        var error = await Assert.ThrowsAsync<CalDavDayAccountException>(() =>
            loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal("Konto 1 („First“): Der Kalender enthält noch nicht unterstützte Serien, Zeitzonen oder Kalenderdaten.",
            IslandWindow.FormatCalendarLoadError(error));
    }

    [Theory]
    [InlineData("xml", "Kalenderdaten sind ungültig oder überschreiten die unterstützten Grenzen.")]
    [InlineData("invalid", "Kalenderdaten sind ungültig oder überschreiten die unterstützten Grenzen.")]
    [InlineData("io", "Die Kalenderantwort konnte nicht gelesen werden.")]
    [InlineData("http", "Der Server hat die Kalenderabfrage mit HTTP 503 abgelehnt.")]
    public async Task CommonQueryFailuresRetainAccountAndSafeReason(string kind, string message)
    {
        Exception cause = kind switch
        {
            "xml" => new XmlException("private detail"),
            "invalid" => new InvalidDataException("private detail"),
            "io" => new IOException("private detail"),
            _ => new HttpRequestException("private detail", null, HttpStatusCode.ServiceUnavailable)
        };
        var loader = new CalDavDayLoader((_, _, _, _) =>
            Task.FromException<IReadOnlyList<CalDavDayEvent>>(cause));

        var error = await Assert.ThrowsAsync<CalDavDayAccountException>(() =>
            loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Same(cause, error.InnerException);
        Assert.Equal($"Konto 1 („First“): {message}", IslandWindow.FormatCalendarLoadError(error));
    }

    [Fact]
    public async Task DisplaysBothEndpointsUsingTheirOwnDaylightSavingOffsets()
    {
        var item = Event("a", "DTSTART:20260329T003000Z\nDTEND:20260329T013000Z\nSUMMARY:Meeting\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 29), DstZone(), CancellationToken.None);

        var start = new DateTimeOffset(2026, 3, 29, 1, 30, 0, TimeSpan.FromHours(1)).ToString("g", CultureInfo.CurrentCulture);
        var end = new DateTimeOffset(2026, 3, 29, 3, 30, 0, TimeSpan.FromHours(2)).ToString("g", CultureInfo.CurrentCulture);
        Assert.Equal($"{start} – {end} · Meeting (First)", Assert.Single(items));
    }

    [Fact]
    public async Task CancellationPreventsLoadingLaterAccounts()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var loader = new CalDavDayLoader((_, _, _, _) =>
        {
            calls++;
            cancellation.Cancel();
            return Task.FromResult<IReadOnlyList<CalDavDayEvent>>([]);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            loader.LoadAsync([Account("First"), Account("Second")], new DateOnly(2026, 3, 1),
                TimeZoneInfo.Utc, cancellation.Token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task RejectsTooManyEventsWithoutReturningPartialResults()
    {
        var item = Event("a", "DTSTART:20260301T120000Z\n");
        var loader = new CalDavDayLoader((_, _, _, _) =>
            Task.FromResult<IReadOnlyList<CalDavDayEvent>>(Enumerable.Repeat(item, 2001).ToArray()));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task AcceptsExactlyTheEventCountLimit()
    {
        var item = Event("a", "DTSTART:20260301T120000Z\n");
        var loader = new CalDavDayLoader((_, _, _, _) =>
            Task.FromResult<IReadOnlyList<CalDavDayEvent>>(Enumerable.Repeat(item, 2000).ToArray()));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1),
            TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(2000, items.Count);
    }

    [Fact]
    public async Task RejectsExcessiveDisplayTextWithoutReturningPartialResults()
    {
        var item = Event("a", "DTSTART;VALUE=DATE:20260301\nSUMMARY:" + new string('a', 1_000_000) + "\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item]));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task AcceptsExactlyTheDisplayTextLimit()
    {
        var title = new string('a', 1_000_000 - "Ganztägig ·  (First)".Length);
        var item = Event("a", "DTSTART;VALUE=DATE:20260301\nSUMMARY:" + title + "\n");
        var loader = new CalDavDayLoader((_, _, _, _) => Task.FromResult<IReadOnlyList<CalDavDayEvent>>([item]));

        var items = await loader.LoadAsync([Account("First")], new DateOnly(2026, 3, 1),
            TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(1_000_000, Assert.Single(items).Length);
    }

    private static CalDavAccount Account(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, CollectionUrl = "https://calendar.example.test/" };

    private static TimeZoneInfo DstZone(int baseOffsetHours = 1)
    {
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday);
        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("test-zone", TimeSpan.FromHours(baseOffsetHours), "test", "standard", "daylight", [rule]);
    }

    private static CalDavDayEvent Event(string uid, string properties)
    {
        var data = $"BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:{uid}\nDTSTAMP:20260301T120000Z\n" +
            properties + "END:VEVENT\nEND:VCALENDAR\n";
        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", data).ReadEventFields());
        return new CalDavDayEvent("/calendar/a.ics", ICalendarEventBaseInterval.Create(fields));
    }
}
