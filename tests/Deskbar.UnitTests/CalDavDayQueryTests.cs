using System.Net;
using System.Text;
using System.Xml.Linq;
using Deskbar.Core;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalDavDayQueryTests
{
    private static readonly Uri Collection = new("https://calendar.example.test/personal/");
    private static readonly DateOnly Day = new(2026, 3, 1);

    [Fact]
    public async Task FiltersAllDayUtcAndInstantEventsAtExclusiveLocalDayBoundaries()
    {
        var calendar = Calendar(
            Event("all-day", "DTSTART;VALUE=DATE:20260301\nDTEND;VALUE=DATE:20260302\n"),
            Event("past-date", "DTSTART;VALUE=DATE:20260228\nDTEND;VALUE=DATE:20260301\n"),
            Event("overlap", "DTSTART:20260228T210000Z\nDTEND:20260228T223000Z\n"),
            Event("ends-at-start", "DTSTART:20260228T210000Z\nDTEND:20260228T220000Z\n"),
            Event("instant-a", "DTSTART:20260228T220000Z\n"),
            Event("instant-b", "DTSTART:20260228T220000Z\n"),
            Event("last-instant", "DTSTART:20260301T215959Z\n"),
            Event("next-day", "DTSTART:20260301T220000Z\n"),
            Event("cancelled", "STATUS:CANCELLED\n"));
        var handler = ResponseHandler(calendar);
        var query = Query(handler);
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

        var result = await query.QueryAsync(Account(), Day, zone, CancellationToken.None);

        Assert.Equal(["all-day", "overlap", "instant-a", "instant-b", "last-instant"],
            result.Select(item => item.BaseInterval.Fields.UidText));
        Assert.All(result, item => Assert.Equal("/calendar/a.ics", item.ResourceHref));
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task QueriesPaddedMonthUsingSelectedAccount()
    {
        var account = Account();
        var handler = new StubHandler(async (request, token) =>
        {
            Assert.Equal(Collection, request.RequestUri);
            Assert.Equal("REPORT", request.Method.Method);
            var document = XDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            XNamespace cal = "urn:ietf:params:xml:ns:caldav";
            var range = Assert.Single(document.Descendants(cal + "time-range"));
            Assert.Equal("20260226T220000Z", (string?)range.Attribute("start"));
            Assert.Equal("20260402T220000Z", (string?)range.Attribute("end"));
            return new HttpResponseMessage(HttpStatusCode.MultiStatus)
            {
                Content = new StringContent("<multistatus xmlns=\"DAV:\" />", Encoding.UTF8, "application/xml")
            };
        });
        var query = new CalDavDayQuery((id, uri) =>
        {
            Assert.Equal(account.Id, id);
            Assert.Equal(Collection, uri);
            return new CalDavCalendarClient(uri, handler);
        });
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

        Assert.Empty(await query.QueryAsync(account, Day, zone, CancellationToken.None));
        Assert.True(handler.Disposed);
    }

    [Theory]
    [InlineData(2026, 3, 29, "20260328T230000Z", "20260329T215959Z", "20260329T220000Z")]
    [InlineData(2026, 10, 25, "20261024T220000Z", "20261025T225959Z", "20261025T230000Z")]
    public async Task UsesActualUtcBoundsAcrossDaylightSavingTransitions(
        int year, int month, int day, string first, string last, string next)
    {
        var calendar = Calendar(
            Event("first", $"DTSTART:{first}\n"),
            Event("last", $"DTSTART:{last}\n"),
            Event("next", $"DTSTART:{next}\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), DstZone(), CancellationToken.None);

        Assert.Equal(["first", "last"], result.Select(item => item.BaseInterval.Fields.UidText));
    }

    [Theory]
    [InlineData("RRULE:FREQ=DAILY\n")]
    [InlineData("RDATE:20260302T120000Z\n")]
    [InlineData("EXDATE:20260302T120000Z\n")]
    [InlineData("EXRULE:FREQ=DAILY\n")]
    [InlineData("RECURRENCE-ID:20260302T120000Z\n")]
    public async Task UnsupportedRecurrenceFailsInsteadOfReturningPartialResults(string recurrence)
    {
        var calendar = Calendar(Event("valid", "DTSTART:20260301T120000Z\n"),
            Event("series", "DTSTART:20260101T120000Z\n" + recurrence));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task TzidTimesFailRatherThanBeingDropped()
    {
        var calendar = Calendar(Event("local", "DTSTART;TZID=Example/Zone:20260301T120000\n"));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task ProjectsLocationFromCalendarResponse()
    {
        var calendar = Calendar(Event("a", "DTSTART:20260301T120000Z\nLOCATION:Room\\, 2\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal("Room, 2", Assert.Single(result).BaseInterval.Fields.LocationText);
    }

    [Fact]
    public async Task InvalidLocationFailsInsteadOfReturningPartialResults()
    {
        var calendar = Calendar(Event("valid", "DTSTART:20260301T100000Z\n"),
            Event("invalid", "DTSTART:20260301T120000Z\nLOCATION:bad\\x\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task FloatingEventsUseTheSelectedDisplayTimeZone()
    {
        var calendar = Calendar(
            Event("inside", "DTSTART:20260301T003000\nDURATION:PT1H\n"),
            Event("outside", "DTSTART:20260302T000000\n"));
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, zone, CancellationToken.None);

        var interval = Assert.Single(result).BaseInterval;
        Assert.Equal("inside", interval.Fields.UidText);
        Assert.Equal(new DateTime(2026, 2, 28, 22, 30, 0, DateTimeKind.Utc), interval.Start);
        Assert.Equal(new DateTime(2026, 2, 28, 23, 30, 0, DateTimeKind.Utc), interval.EndExclusive);
    }

    [Fact]
    public async Task SkippedFloatingTimeFailsInsteadOfReturningPartialResults()
    {
        var calendar = Calendar(Event("valid", "DTSTART:20260329T010000Z\n"),
            Event("skipped", "DTSTART:20260329T023000\n"));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), new DateOnly(2026, 3, 29),
                DstZone(), CancellationToken.None));
    }

    [Fact]
    public async Task SchedulingMessagesAreNotInterpretedAsAppointments()
    {
        var calendar = "BEGIN:VCALENDAR\nMETHOD:CANCEL\n" +
            Event("a", "DTSTART:20260301T120000Z\n") + "END:VCALENDAR\n";

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData("STATUS:OTHER\n")]
    [InlineData("STATUS:CONFIRMED\nSTATUS:CANCELLED\n")]
    [InlineData("STATUS;VALUE=URI:CANCELLED\n")]
    [InlineData("STATUS;VALUE=TEXT;VALUE=TEXT:CANCELLED\n")]
    public async Task InvalidStatusFailsInsteadOfSilentlyHidingAnEvent(string status)
    {
        var calendar = Calendar(Event("a", "DTSTART:20260301T120000Z\n" + status));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task AmbiguousMidnightIsRejectedBeforeNetworkAccess()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1);
        var zone = CreateZone(start, end);
        var query = new CalDavDayQuery((_, _) => throw new InvalidOperationException("Unexpected network access."));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            query.QueryAsync(Account(), new DateOnly(2026, 11, 1), zone, CancellationToken.None));
    }

    [Fact]
    public async Task SkippedMidnightIsRejectedBeforeNetworkAccess()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 1);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1);
        var query = new CalDavDayQuery((_, _) => throw new InvalidOperationException("Unexpected network access."));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            query.QueryAsync(Account(), Day, CreateZone(start, end), CancellationToken.None));
    }

    [Fact]
    public async Task CancellationStopsTheRequestAndDisposesTheClient()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The delay should be cancelled.");
        });
        using var cancellation = new CancellationTokenSource();
        var pending = Query(handler).QueryAsync(Account(), Day, TimeZoneInfo.Utc, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.True(handler.Disposed);
    }

    [Fact]
    public async Task AuthenticationFailureIsReportedWithoutAnEmptyResult()
    {
        var handler = new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            Query(handler).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.True(handler.Disposed);
    }

    private static CalDavDayQuery Query(StubHandler handler) =>
        new((_, uri) => new CalDavCalendarClient(uri, handler));

    private static CalDavAccount Account() =>
        new() { Id = Guid.NewGuid(), Name = "Personal", CollectionUrl = Collection.AbsoluteUri };

    private static string Event(string uid, string properties) =>
        $"BEGIN:VEVENT\nUID:{uid}\nDTSTAMP:20260301T120000Z\n{properties}END:VEVENT\n";

    private static string Calendar(params string[] events) =>
        "BEGIN:VCALENDAR\n" + string.Concat(events) + "END:VCALENDAR\n";

    private static StubHandler ResponseHandler(string calendar) => new((_, _) =>
    {
        XNamespace dav = "DAV:";
        XNamespace cal = "urn:ietf:params:xml:ns:caldav";
        var response = new XDocument(new XElement(dav + "multistatus",
            new XElement(dav + "response", new XElement(dav + "href", "/calendar/a.ics"),
                new XElement(dav + "propstat",
                    new XElement(dav + "prop", new XElement(cal + "calendar-data", calendar)),
                    new XElement(dav + "status", "HTTP/1.1 200 OK")))));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.MultiStatus)
        {
            Content = new StringContent(response.ToString(), Encoding.UTF8, "application/xml")
        });
    });

    private static TimeZoneInfo DstZone()
    {
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday);
        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday);
        return CreateZone(start, end);
    }

    private static TimeZoneInfo CreateZone(TimeZoneInfo.TransitionTime start, TimeZoneInfo.TransitionTime end)
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("test-zone", TimeSpan.FromHours(1), "test", "standard", "daylight", [rule]);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public bool Disposed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposed = true;
            base.Dispose(disposing);
        }
    }
}
