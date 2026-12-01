using System.Globalization;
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
    [InlineData("RRULE:FREQ=DAILY;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=DAILY;BYMONTHDAY=1\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYMONTHDAY=1\n")]
    [InlineData("RRULE:FREQ=DAILY;BYMONTH=1\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTH=1\n")]
    [InlineData("EXRULE:FREQ=DAILY\n")]
    [InlineData("RECURRENCE-ID:20260302T120000Z\n")]
    public async Task UnsupportedRecurrenceFailsInsteadOfReturningPartialResults(string recurrence)
    {
        var calendar = Calendar(Event("valid", "DTSTART:20260301T120000Z\n"),
            Event("series", "DTSTART:20260101T120000Z\n" + recurrence));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData(2026, 2, 27, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 1, true)]
    [InlineData(2026, 3, 3, true)]
    [InlineData(2026, 3, 5, false)]
    public async Task ExpandsDailyUtcTimedSeriesWithIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260227T120000Z\nDTEND:20260227T133000Z\n" +
            "RRULE:FREQ=DAILY;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = Assert.Single(result).BaseInterval;
            Assert.Equal(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), interval.Start);
            Assert.Equal(new DateTime(year, month, day, 13, 30, 0, DateTimeKind.Utc), interval.EndExclusive);
        }
    }

    [Theory]
    [InlineData(2026, 1, 30, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 30, true)]
    [InlineData(2026, 4, 30, true)]
    [InlineData(2026, 5, 30, true)]
    [InlineData(2026, 6, 30, false)]
    public async Task ExpandsMonthlyUtcTimedSeriesOnStartDaySkippingMissingMonthsWithoutConsumingCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nDTEND:20260130T133000Z\n" +
            "RRULE:FREQ=MONTHLY;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = Assert.Single(result).BaseInterval;
            Assert.Equal(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), interval.Start);
            Assert.Equal(new DateTime(year, month, day, 13, 30, 0, DateTimeKind.Utc), interval.EndExclusive);
        }
    }

    [Theory]
    [InlineData(2024, 1, 31, true)]
    [InlineData(2024, 3, 31, true)]
    [InlineData(2024, 5, 31, true)]
    [InlineData(2024, 7, 31, false)]
    public async Task ExpandsMonthlyUtcTimedSeriesAtTheConfiguredInterval(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20240131T120000Z\nRRULE:FREQ=MONTHLY;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 30, true)]
    [InlineData(2026, 2, 15, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 15, true)]
    [InlineData(2026, 3, 30, true)]
    [InlineData(2026, 4, 15, false)]
    public async Task MonthlyUtcTimedByMonthDayExpandsSelectedDaysAndHonorsCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nDTEND:20260130T133000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=15,30;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = Assert.Single(result).BaseInterval;
            Assert.Equal(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), interval.Start);
            Assert.Equal(new DateTime(year, month, day, 13, 30, 0, DateTimeKind.Utc), interval.EndExclusive);
        }
    }

    [Fact]
    public async Task MonthlyUtcTimedByMonthDayIncludesLaterDatesInTheStartMonth()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260115T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=15,30;COUNT=2\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(result).BaseInterval.Start);
    }

    [Theory]
    [InlineData(2026, 1, 31, true)]
    [InlineData(2026, 2, 28, true)]
    [InlineData(2026, 3, 31, true)]
    [InlineData(2026, 4, 30, true)]
    [InlineData(2026, 5, 31, false)]
    public async Task MonthlyUtcTimedByMonthDaySupportsNegativeValuesAndDeduplicatesDates(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260131T120000Z\nRRULE:FREQ=MONTHLY;BYMONTHDAY=31,-1;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 30, true)]
    [InlineData(2026, 1, 31, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 30, true)]
    [InlineData(2026, 3, 31, true)]
    [InlineData(2026, 4, 30, false)]
    public async Task MonthlyUtcTimedByMonthDaySkipsMissingDatesWithoutConsumingCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nRRULE:FREQ=MONTHLY;BYMONTHDAY=30,31;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 30, true)]
    [InlineData(2026, 2, 15, false)]
    [InlineData(2026, 3, 15, true)]
    [InlineData(2026, 3, 30, true)]
    [InlineData(2026, 5, 15, false)]
    public async Task MonthlyUtcTimedByMonthDayHonorsIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\n" +
            "RRULE:FREQ=MONTHLY;INTERVAL=2;BYMONTHDAY=15,30;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Fact]
    public async Task MonthlyUtcTimedByMonthDayUsesInclusiveUntil()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=15,30;UNTIL=20260315T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task MonthlyUtcTimedByMonthDayExceptionsDoNotExtendCountAndAdditionsRemainIncluded()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nRRULE:FREQ=MONTHLY;BYMONTHDAY=15,30;COUNT=3\n" +
            "EXDATE;VALUE=DATE-TIME:20260215T120000Z\n" +
            "RDATE;VALUE=DATE-TIME:20260430T120000Z\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var lastRuleOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var addition = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Equal(new DateTime(2026, 3, 15, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(lastRuleOccurrence).BaseInterval.Start);
        Assert.Empty(afterCount);
        Assert.Equal(new DateTime(2026, 4, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(addition).BaseInterval.Start);
    }

    [Fact]
    public async Task MonthlyUtcTimedByMonthDayIncludesAnEarlierOverlappingOccurrence()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260131T120000Z\nDTEND:20260201T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=31;COUNT=1\n"));

        var overlap = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 31, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(overlap).BaseInterval.Start);
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 1, 30, true)]
    [InlineData(2026, 2, 2, true)]
    [InlineData(2026, 2, 27, true)]
    [InlineData(2026, 3, 2, false)]
    public async Task MonthlyUtcTimedByDaySupportsOrdinalsAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=1MO,-1FR;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 1, 12, true)]
    [InlineData(2026, 1, 19, true)]
    [InlineData(2026, 1, 26, false)]
    [InlineData(2026, 1, 30, false)]
    public async Task MonthlyUtcTimedByDayAndByMonthDayUseTheirIntersection(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=5,12,19,26;BYDAY=MO;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Fact]
    public async Task MonthlyUtcTimedByDayDeduplicatesOverlappingSelectors()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\nRRULE:FREQ=MONTHLY;BYDAY=MO,1MO;COUNT=2\n"));

        var firstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var secondMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 19), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(firstMonday);
        Assert.Single(secondMonday);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyUtcTimedByDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:16000131T120000Z\nRRULE:FREQ=MONTHLY;BYDAY=-1MO;COUNT=4800\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 27, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 1, 6, true)]
    [InlineData(2026, 1, 12, true)]
    [InlineData(2026, 1, 13, false)]
    [InlineData(2026, 2, 2, false)]
    public async Task MonthlyUtcTimedByDayHonorsIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,TU;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Fact]
    public async Task MonthlyUtcTimedByDayUsesInclusiveUntil()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,-1FR;UNTIL=20260227T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 27, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task MonthlyUtcTimedByDayMustIncludeTheStartWeekday()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\nRRULE:FREQ=MONTHLY;BYDAY=TU\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyUtcTimedBySetPositionSelectsLastWeekdayAndHonorsCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=3\n"));

        var january = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var february = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var march = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(january).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 27, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(february).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 31, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(march).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyUtcTimedBySetPositionAppliesAfterSelectorIntersection()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260101T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=1,5,12,19,26;BYDAY=MO,TU,WE,TH,FR,SA,SU;" +
            "BYSETPOS=1,-1;COUNT=2\n"));

        var first = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var last = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 26), TimeZoneInfo.Utc, CancellationToken.None);
        var secondMonth = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(first);
        Assert.Single(last);
        Assert.Empty(secondMonth);
    }

    [Fact]
    public async Task MonthlyUtcTimedBySetPositionMustSelectStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=1,5,12,19,26;BYDAY=MO,TU,WE,TH,FR,SA,SU;" +
            "BYSETPOS=1,-1\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyUtcTimedBySetPositionCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:16000131T120000Z\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=4800\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 31, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyUtcTimedByDayExceptionsDoNotExtendCountAndAdditionsRemainIncluded()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\nRRULE:FREQ=MONTHLY;BYDAY=MO,FR;COUNT=3\n" +
            "EXDATE;VALUE=DATE-TIME:20260109T120000Z\n" +
            "RDATE;VALUE=DATE-TIME:20260116T120000Z\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 9), TimeZoneInfo.Utc, CancellationToken.None);
        var lastRuleOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var addition = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 16), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 19), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Equal(new DateTime(2026, 1, 12, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(lastRuleOccurrence).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 16, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(addition).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyUtcTimedUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\n" +
            "RRULE:FREQ=MONTHLY;UNTIL=20260330T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 3, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task MonthlyUtcTimedSeriesIncludesAnEarlierOverlappingOccurrence()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nDTEND:20260201T120000Z\n" +
            "RRULE:FREQ=MONTHLY;COUNT=1\n"));

        var overlap = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(overlap).BaseInterval.Start);
    }

    [Fact]
    public async Task MonthlyUtcExceptionsDoNotExtendCountAndAdditionalDatesRemainIncluded()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nRRULE:FREQ=MONTHLY;COUNT=2\n" +
            "EXDATE;VALUE=DATE-TIME:20260330T120000Z\n" +
            "RDATE;VALUE=DATE-TIME:20260430T120000Z\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var addition = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 5, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Equal(new DateTime(2026, 4, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(addition).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Theory]
    [InlineData(2024, 12, 25, true)]
    [InlineData(2025, 12, 25, false)]
    [InlineData(2026, 12, 25, true)]
    [InlineData(2028, 12, 25, true)]
    [InlineData(2030, 12, 25, false)]
    public async Task ExpandsYearlyUtcTimedSeriesWithIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20241225T140000Z\nDTEND:20241225T150000Z\n" +
            "RRULE:FREQ=YEARLY;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = Assert.Single(result).BaseInterval;
            Assert.Equal(new DateTime(year, month, day, 14, 0, 0, DateTimeKind.Utc), interval.Start);
            Assert.Equal(new DateTime(year, month, day, 15, 0, 0, DateTimeKind.Utc), interval.EndExclusive);
        }
    }

    [Fact]
    public async Task YearlyUtcTimedLeapDaySkipsNonLeapYearsWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20240229T120000Z\nRRULE:FREQ=YEARLY;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var nonLeapYear = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2032, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2036, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Empty(nonLeapYear);
        Assert.Single(second);
        Assert.Single(third);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUtcTimedUntilIsInclusiveForLeapDaySeries()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20240229T120000Z\nRRULE:FREQ=YEARLY;UNTIL=20280229T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2032, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2028, 2, 29, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task YearlyUtcTimedLeapDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:16000229T120000Z\nRRULE:FREQ=YEARLY;COUNT=98\n"));

        var lastCountedLeapYear = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2004, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(lastCountedLeapYear);
        Assert.Empty(afterCount);
    }

    [Theory]
    [InlineData(2026, 1, 31, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 31, true)]
    [InlineData(2026, 7, 31, true)]
    [InlineData(2026, 10, 31, false)]
    public async Task YearlyUtcTimedByMonthDaySelectsAllMonthsAndSkipsMissingDates(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260131T120000Z\nRRULE:FREQ=YEARLY;BYMONTHDAY=31;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2024, 2, 29, true)]
    [InlineData(2024, 3, 31, true)]
    [InlineData(2025, 2, 28, true)]
    [InlineData(2025, 3, 31, false)]
    public async Task YearlyUtcTimedByMonthAndByMonthDayUseTheirIntersection(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20240229T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=2,3;BYMONTHDAY=-1;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 15, true)]
    [InlineData(2026, 3, 15, true)]
    [InlineData(2027, 1, 15, false)]
    [InlineData(2028, 1, 15, true)]
    [InlineData(2028, 3, 15, false)]
    public async Task YearlyUtcTimedByMonthHonorsIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260115T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Fact]
    public async Task YearlyUtcTimedByMonthSkipsMissingLeapDayWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20240229T120000Z\nRRULE:FREQ=YEARLY;BYMONTH=2,3;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var firstYearMarch = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var missingLeapDay = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var secondYearMarch = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Single(firstYearMarch);
        Assert.Empty(missingLeapDay);
        Assert.Single(secondYearMarch);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUtcTimedByMonthDayDoesNotCountSelectedDatesBeforeStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260228T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,2;BYMONTHDAY=1,-1;COUNT=2\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var nextYearFirstOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 28, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(start).BaseInterval.Start);
        Assert.Single(nextYearFirstOccurrence);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUtcTimedByMonthDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:16000131T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTHDAY=1,-1;INTERVAL=2;COUNT=4799\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1998, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1998, 12, 31, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUtcTimedByMonthDayUsesInclusiveUntil()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20240229T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=2,3;BYMONTHDAY=-1;UNTIL=20250331T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2025, 3, 31, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task YearlyUtcTimedByMonthDayMustIncludeTheStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260115T120000Z\nRRULE:FREQ=YEARLY;BYMONTHDAY=16\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task YearlyUtcTimedByMonthMustIncludeTheStartMonth()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260227T120000Z\nRRULE:FREQ=YEARLY;BYMONTH=3\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 1, 7, true)]
    [InlineData(2026, 1, 12, true)]
    [InlineData(2026, 1, 14, false)]
    public async Task YearlyUtcTimedByDaySelectsWeekdaysAcrossTheYear(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\nRRULE:FREQ=YEARLY;BYDAY=MO,WE;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 12, 25, true)]
    [InlineData(2027, 1, 4, true)]
    [InlineData(2027, 12, 31, false)]
    public async Task YearlyUtcTimedByDayOrdinalsWithoutByMonthUseYearScopeAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYDAY=1MO,-1FR;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 1, 30, true)]
    [InlineData(2026, 3, 2, true)]
    [InlineData(2026, 3, 27, false)]
    public async Task YearlyUtcTimedByDayOrdinalsWithByMonthUseMonthScope(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=1MO,-1FR;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Theory]
    [InlineData(2026, 1, 5, true)]
    [InlineData(2026, 1, 12, true)]
    [InlineData(2026, 1, 19, true)]
    [InlineData(2026, 1, 26, false)]
    [InlineData(2026, 1, 30, false)]
    public async Task YearlyUtcTimedByDayAndByMonthDayUseTheirIntersection(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTHDAY=5,12,19,26;BYDAY=MO;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
    }

    [Fact]
    public async Task YearlyUtcTimedByDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:16000103T120000Z\nRRULE:FREQ=YEARLY;BYDAY=MO;COUNT=20871\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 3), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 27, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUtcTimedByDayMustIncludeTheStartWeekday()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\nRRULE:FREQ=YEARLY;BYDAY=TU\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task YearlyUtcTimedBySetPositionSelectsAcrossTheYear()
    {
        var firstMonday = Calendar(Event("first-monday",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=MO;BYSETPOS=1;COUNT=2\n"));
        var lastMonday = Calendar(Event("last-monday",
            "DTSTART:20260330T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=MO;BYSETPOS=-1;COUNT=2\n"));

        var first = await Query(ResponseHandler(firstMonday)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var nextFirst = await Query(ResponseHandler(firstMonday)).QueryAsync(
            Account(), new DateOnly(2027, 1, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var last = await Query(ResponseHandler(lastMonday)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var nextLast = await Query(ResponseHandler(lastMonday)).QueryAsync(
            Account(), new DateOnly(2027, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var unselected = await Query(ResponseHandler(lastMonday)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 5, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(first).BaseInterval.Start);
        Assert.Equal(new DateTime(2027, 1, 4, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(nextFirst).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 30, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(last).BaseInterval.Start);
        Assert.Equal(new DateTime(2027, 3, 29, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(nextLast).BaseInterval.Start);
        Assert.Empty(unselected);
    }

    [Fact]
    public async Task YearlyUtcTimedBySetPositionCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("leap-day",
            "DTSTART:16000229T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=29;BYSETPOS=1,-1;COUNT=97\n"));

        var finalCountedDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1996, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1996, 2, 29, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(finalCountedDate).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUtcTimedBySetPositionMustSelectStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260105T120000Z\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=MO;BYSETPOS=-1\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData(2026, 2, 18, true)]
    [InlineData(2026, 2, 25, false)]
    [InlineData(2026, 3, 4, true)]
    [InlineData(2026, 3, 11, false)]
    [InlineData(2026, 3, 18, true)]
    [InlineData(2026, 4, 1, false)]
    public async Task ExpandsWeeklyUtcTimedSeriesOnTheStartWeekdayWithIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nDTEND:20260218T133000Z\n" +
            "RRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = Assert.Single(result).BaseInterval;
            Assert.Equal(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), interval.Start);
            Assert.Equal(new DateTime(year, month, day, 13, 30, 0, DateTimeKind.Utc), interval.EndExclusive);
        }
    }

    [Theory]
    [InlineData(2026, 2, 18, true)]
    [InlineData(2026, 2, 20, true)]
    [InlineData(2026, 2, 23, false)]
    [InlineData(2026, 2, 25, false)]
    [InlineData(2026, 3, 2, true)]
    [InlineData(2026, 3, 4, true)]
    [InlineData(2026, 3, 6, true)]
    [InlineData(2026, 3, 9, false)]
    public async Task ExpandsWeeklyUtcTimedByDayWithinSelectedIntervalWeeksAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nDTEND:20260218T133000Z\n" +
            "RRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE,FR;COUNT=5\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = Assert.Single(result).BaseInterval;
            Assert.Equal(new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Utc), interval.Start);
            Assert.Equal(new DateTime(year, month, day, 13, 30, 0, DateTimeKind.Utc), interval.EndExclusive);
        }
    }

    [Fact]
    public async Task WeeklyUtcTimedByDayUsesMondayAsTheDefaultWeekStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260222T120000Z\nRRULE:FREQ=WEEKLY;BYDAY=SU,MO;COUNT=3\n"));

        var sunday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 22), TimeZoneInfo.Utc, CancellationToken.None);
        var monday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 23), TimeZoneInfo.Utc, CancellationToken.None);
        var nextSunday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 22, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(sunday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 23, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(monday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(nextSunday).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task WeeklyUtcTimedByDayUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\n" +
            "RRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR;UNTIL=20260220T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 20), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 23), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 20, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task WeeklyUtcTimedByDayExceptionsDoNotExtendCountAndAdditionsRemainIncluded()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nRRULE:FREQ=WEEKLY;BYDAY=WE,FR;COUNT=2\n" +
            "EXDATE;VALUE=DATE-TIME:20260220T120000Z\n" +
            "RDATE;VALUE=DATE-TIME:20260302T120000Z\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 20), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 25), TimeZoneInfo.Utc, CancellationToken.None);
        var addition = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Empty(afterCount);
        Assert.Equal(new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(addition).BaseInterval.Start);
    }

    [Fact]
    public async Task WeeklyUtcTimedUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nRRULE:FREQ=WEEKLY;UNTIL=20260304T120000Z\n"));

        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 11), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 3, 4, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(until).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task WeeklyUtcExceptionsDoNotExtendCountAndAdditionalDatesRemainIncluded()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nRRULE:FREQ=WEEKLY;COUNT=2\n" +
            "EXDATE;VALUE=DATE-TIME:20260225T120000Z\n" +
            "RDATE;VALUE=DATE-TIME:20260311T120000Z\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 25), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var addition = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 11), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Empty(afterCount);
        Assert.Equal(new DateTime(2026, 3, 11, 12, 0, 0, DateTimeKind.Utc),
            Assert.Single(addition).BaseInterval.Start);
    }

    [Theory]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=1MO\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=MO;WKST=SU\n")]
    public async Task RejectsUnsupportedWeeklyUtcTimedByDayRules(string recurrence)
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\n" + recurrence));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsDuplicateWeekdaysInWeeklyUtcTimedByDayRules()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nRRULE:FREQ=WEEKLY;BYDAY=MO,MO\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task WeeklyUtcTimedByDayMustIncludeTheStartWeekday()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260218T120000Z\nRRULE:FREQ=WEEKLY;BYDAY=MO,FR\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task DailyUtcTimedSeriesUsesInclusiveUntilAndUtcDateTimeExceptionsAndAdditions()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260228T120000Z\nDURATION:PT90M\n" +
            "RRULE:FREQ=DAILY;UNTIL=20260302T120000Z\n" +
            "RDATE;VALUE=DATE-TIME:20260304T120000Z,20260304T130000Z,20260304T120000Z\n" +
            "EXDATE;VALUE=DATE-TIME:20260301T120000Z\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var until = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 3), TimeZoneInfo.Utc, CancellationToken.None);
        var addition = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 4), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        var untilInterval = Assert.Single(until).BaseInterval;
        Assert.Equal(new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc), untilInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 2, 13, 30, 0, DateTimeKind.Utc), untilInterval.EndExclusive);
        Assert.Empty(afterUntil);
        Assert.Equal([
            new DateTime(2026, 3, 4, 12, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 3, 4, 13, 0, 0, DateTimeKind.Utc)],
            addition.Select(item => item.BaseInterval.Start));
    }

    [Fact]
    public async Task DailyUtcTimedSeriesUsesTheSelectedLocalDayBounds()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260228T230000Z\nDTEND:20260301T010000Z\nRRULE:FREQ=DAILY;COUNT=2\n"));
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus-two", TimeSpan.FromHours(2), "plus-two", "plus-two");

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), zone, CancellationToken.None);

        var interval = Assert.Single(result).BaseInterval;
        Assert.Equal(new DateTime(2026, 2, 28, 23, 0, 0, DateTimeKind.Utc), interval.Start);
        Assert.Equal(new DateTime(2026, 3, 1, 1, 0, 0, DateTimeKind.Utc), interval.EndExclusive);
    }

    [Theory]
    [InlineData("RRULE:FREQ=DAILY;UNTIL=20260304\n")]
    [InlineData("RRULE:FREQ=DAILY;COUNT=2;UNTIL=20260304T120000Z\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=0\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=-32\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=31,31\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTHDAY=0\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTHDAY=32\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=0\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=13\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=2,2\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=1;BYMONTH=2\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=0;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=1,1;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=1\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYSETPOS=1\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=1;BYSETPOS=367\n")]
    [InlineData("RRULE:FREQ=DAILY\nRDATE;VALUE=DATE:20260302\n")]
    [InlineData("RRULE:FREQ=DAILY\nEXDATE;VALUE=DATE:20260302\n")]
    public async Task InvalidTimedRecurrenceValuesFailWithoutPartialResults(string recurrence)
    {
        var calendar = Calendar(Event("valid", "DTSTART:20260301T120000Z\n"),
            Event("series", "DTSTART:20260228T120000Z\n" + recurrence));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData("RRULE:FREQ=DAILY;BYDAY=MO;BYSETPOS=1\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=MO;BYSETPOS=1\n")]
    public async Task TimedBySetPositionIsUnsupportedOutsideMonthlyAndYearlyFrequencies(string recurrence)
    {
        var calendar = Calendar(Event("series", "DTSTART:20260223T120000Z\n" + recurrence));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 2, 23), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task TimedRecurrenceRejectsFloatingStartTimes()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260228T120000\nRRULE:FREQ=DAILY;COUNT=2\n"));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyUtcTimedByMonthDayMustIncludeTheStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260130T120000Z\nRRULE:FREQ=MONTHLY;BYMONTHDAY=31\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsExcessiveOverlappingUtcTimedOccurrences()
    {
        var calendar = Calendar(Event("valid", "DTSTART:20260301T120000Z\n"),
            Event("series", "DTSTART:20100101T120000Z\nDURATION:P3000D\nRRULE:FREQ=DAILY\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData(2026, 2, 26, false)]
    [InlineData(2026, 2, 27, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 1, true)]
    [InlineData(2026, 3, 3, true)]
    [InlineData(2026, 3, 5, false)]
    public async Task ExpandsDailyAllDaySeriesWithIntervalAndCount(int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nRRULE:COUNT=3;INTERVAL=2;FREQ=DAILY\nSUMMARY:Daily\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), DstZone(), CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            var interval = result[0].BaseInterval;
            Assert.Equal(new DateTime(year, month, day), interval.Start);
            Assert.Equal(interval.Start.AddDays(1), interval.EndExclusive);
            Assert.Equal("Daily", interval.Fields.SummaryText);
        }
    }

    [Theory]
    [InlineData(2026, 2, 17, false)]
    [InlineData(2026, 2, 18, true)]
    [InlineData(2026, 2, 25, false)]
    [InlineData(2026, 3, 4, true)]
    [InlineData(2026, 3, 18, true)]
    [InlineData(2026, 4, 1, false)]
    public async Task ExpandsWeeklyAllDaySeriesOnStartWeekdayWithIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260218\nRRULE:COUNT=3;INTERVAL=2;FREQ=WEEKLY\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), DstZone(), CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            Assert.Equal(new DateTime(year, month, day), result[0].BaseInterval.Start);
        }
    }

    [Theory]
    [InlineData(2026, 2, 18, true)]
    [InlineData(2026, 2, 19, false)]
    [InlineData(2026, 2, 20, true)]
    [InlineData(2026, 2, 23, false)]
    [InlineData(2026, 3, 2, true)]
    [InlineData(2026, 3, 4, true)]
    [InlineData(2026, 3, 6, true)]
    [InlineData(2026, 3, 9, false)]
    [InlineData(2026, 3, 11, false)]
    public async Task ExpandsWeeklyByDayWithinSelectedIntervalWeeksAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260218\nRRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE,FR;COUNT=5\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            Assert.Equal(new DateTime(year, month, day), result[0].BaseInterval.Start);
        }
    }

    [Fact]
    public async Task WeeklyByDayUsesMondayAsTheDefaultWeekStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260222\nRRULE:FREQ=WEEKLY;BYDAY=SU,MO;COUNT=3\n"));

        var sunday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 22), TimeZoneInfo.Utc, CancellationToken.None);
        var monday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 23), TimeZoneInfo.Utc, CancellationToken.None);
        var nextSunday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 22), Assert.Single(sunday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 23), Assert.Single(monday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 1), Assert.Single(nextSunday).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task WeeklyByDayUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260218\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR;UNTIL=20260225\n"));

        var untilDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 25), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 25), Assert.Single(untilDate).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task WeeklyByDayRejectsExcessiveOverlappingOccurrenceCandidates()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20100101\nDURATION:P6000D\n" +
            "RRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task WeeklyUntilIsInclusiveAndLongOccurrencesCanOverlap()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260218\nDURATION:P10D\nRRULE:FREQ=WEEKLY;UNTIL=20260225\n"));

        var overlap = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var lastDay = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 6), TimeZoneInfo.Utc, CancellationToken.None);
        var afterEnd = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 7), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal([new DateTime(2026, 2, 18), new DateTime(2026, 2, 25)],
            overlap.Select(item => item.BaseInterval.Start));
        Assert.Equal(new DateTime(2026, 2, 25), Assert.Single(lastDay).BaseInterval.Start);
        Assert.Empty(afterEnd);
    }

    [Fact]
    public async Task WeeklyOccurrencesKeepStartWeekdayAcrossLeapDay()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240226\nDURATION:P5D\nRRULE:FREQ=WEEKLY;COUNT=3\n"));

        var leapDay = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var nextWeek = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var finalOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 11), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 18), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 2, 26), Assert.Single(leapDay).BaseInterval.Start);
        Assert.Equal(new DateTime(2024, 3, 4), Assert.Single(nextWeek).BaseInterval.Start);
        Assert.Equal(new DateTime(2024, 3, 11), Assert.Single(finalOccurrence).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task WeeklyExceptionsAndAdditionalDatesRespectCountAndDeduplication()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260218\nDURATION:P2D\nRRULE:FREQ=WEEKLY;COUNT=2\n" +
            "RDATE;VALUE=DATE:20260225,20260301,20260301\nEXDATE;VALUE=DATE:20260225\n"));

        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 25), TimeZoneInfo.Utc, CancellationToken.None);
        var added = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 4), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(excluded);
        Assert.Equal(new DateTime(2026, 3, 1), Assert.Single(added).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task LargeWeeklyIntervalDoesNotOverflow()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260218\n" +
            "RRULE:FREQ=WEEKLY;INTERVAL=2147483647;COUNT=3;BYDAY=WE,FR\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 18), TimeZoneInfo.Utc, CancellationToken.None);
        var sameWeek = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 20), TimeZoneInfo.Utc, CancellationToken.None);
        var later = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Equal(new DateTime(2026, 2, 20), Assert.Single(sameWeek).BaseInterval.Start);
        Assert.Empty(later);
    }

    [Theory]
    [InlineData(2024, 1, 31, true)]
    [InlineData(2024, 2, 29, false)]
    [InlineData(2024, 3, 31, true)]
    [InlineData(2024, 4, 30, false)]
    [InlineData(2024, 5, 31, true)]
    [InlineData(2024, 7, 31, true)]
    [InlineData(2024, 8, 31, false)]
    public async Task ExpandsMonthlyAllDaySeriesOnStartDayAndSkipsMissingDates(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240131\nRRULE:FREQ=MONTHLY;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            Assert.Equal(new DateTime(year, month, day), result[0].BaseInterval.Start);
        }
    }

    [Fact]
    public async Task MonthlyByMonthDayExpandsMultiplePositiveDaysAndSkipsMissingDates()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260130\nRRULE:FREQ=MONTHLY;BYMONTHDAY=30,31;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var skippedMonth = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 30), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 31), Assert.Single(second).BaseInterval.Start);
        Assert.Empty(skippedMonth);
        Assert.Equal(new DateTime(2026, 3, 30), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByMonthDaySupportsNegativeDaysAndDeduplicatesEquivalentDates()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260131\nRRULE:FREQ=MONTHLY;BYMONTHDAY=31,-1;COUNT=4\n"));

        var february = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var march = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var april = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 5, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 28), Assert.Single(february).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 31), Assert.Single(march).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 4, 30), Assert.Single(april).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByMonthDayRespectsIntervalAndInclusiveUntil()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=15,30;INTERVAL=2;UNTIL=20260530\n"));

        var finalDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 5, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var excludedByUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 7, 15), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 5, 30), Assert.Single(finalDate).BaseInterval.Start);
        Assert.Empty(excludedByUntil);
    }

    [Fact]
    public async Task MonthlyByMonthDayIntervalCountCountsOnlyMatchingOccurrences()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=15,30;INTERVAL=2;COUNT=3\n"));

        var first = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 15), Assert.Single(first).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 30), Assert.Single(second).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 15), Assert.Single(third).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByMonthDaySkipsNegativeDatesOutsideShortMonths()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260101\nRRULE:FREQ=MONTHLY;BYMONTHDAY=-31;COUNT=2\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var missingFebruaryDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 1), Assert.Single(start).BaseInterval.Start);
        Assert.Empty(missingFebruaryDate);
        Assert.Equal(new DateTime(2026, 3, 1), Assert.Single(second).BaseInterval.Start);
    }

    [Fact]
    public async Task MonthlyByMonthDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000131\nRRULE:FREQ=MONTHLY;BYMONTHDAY=31;COUNT=2800\n"));

        var lastCountedDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 31), Assert.Single(lastCountedDate).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByMonthDayMustIncludeStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\nRRULE:FREQ=MONTHLY;BYMONTHDAY=31\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyByMonthDayCountDoesNotIncludeSelectedDaysBeforeStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260131\nRRULE:FREQ=MONTHLY;BYMONTHDAY=1,31;COUNT=2\n"));

        var beforeStart = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var secondOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(beforeStart);
        Assert.Equal(new DateTime(2026, 1, 31), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 1), Assert.Single(secondOccurrence).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByDaySupportsWeekdaysAndPositiveNegativeOrdinals()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\nRRULE:FREQ=MONTHLY;BYDAY=1MO,-1FR;COUNT=4\n"));

        var firstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var lastFriday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var nextFirstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 2), TimeZoneInfo.Utc, CancellationToken.None);
        var nextLastFriday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 5), Assert.Single(firstMonday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 30), Assert.Single(lastFriday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 2), Assert.Single(nextFirstMonday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 27), Assert.Single(nextLastFriday).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByDaySupportsMultipleUnordinalWeekdaysAndIntervalCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\nRRULE:FREQ=MONTHLY;BYDAY=MO,TU;INTERVAL=2;COUNT=3\n"));

        var startMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var nextTuesday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 6), TimeZoneInfo.Utc, CancellationToken.None);
        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 13), TimeZoneInfo.Utc, CancellationToken.None);
        var outsideInterval = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 5), Assert.Single(startMonday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 6), Assert.Single(nextTuesday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 12), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
        Assert.Empty(outsideInterval);
    }

    [Fact]
    public async Task MonthlyByDayDeduplicatesOverlappingSelectors()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\nRRULE:FREQ=MONTHLY;BYDAY=MO,1MO;COUNT=2\n"));

        var firstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var secondMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 19), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 5), Assert.Single(firstMonday).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 12), Assert.Single(secondMonday).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByDayCountDoesNotIncludeMatchingDatesBeforeStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260112\nRRULE:FREQ=MONTHLY;BYDAY=MO;COUNT=2\n"));

        var beforeStart = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 19), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 26), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(beforeStart);
        Assert.Equal(new DateTime(2026, 1, 12), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 19), Assert.Single(second).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByDayCountExcludesEarlierStartMonthMatchesInLaterPeriods()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260119\nRRULE:FREQ=MONTHLY;BYDAY=MO;COUNT=3\n"));

        var thirdOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 2), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 9), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(thirdOccurrence);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000131\nRRULE:FREQ=MONTHLY;BYDAY=-1MO;COUNT=4800\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 27), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyByDayMustIncludeStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\nRRULE:FREQ=MONTHLY;BYDAY=MO\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyByDayUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\nRRULE:FREQ=MONTHLY;BYDAY=MO,-1FR;UNTIL=20260227\n"));

        var untilDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 27), Assert.Single(untilDate).BaseInterval.Start);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task MonthlyByDayAndByMonthDayUseTheirIntersection()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=5,12,19,26,-3,-2;BYDAY=MO,TH;COUNT=6\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var fourth = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 26), TimeZoneInfo.Utc, CancellationToken.None);
        var fifth = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var sixth = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var rejectedByWeekday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var rejectedByMonthDay = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 8), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 12), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 5), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 12), Assert.Single(second).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 26), Assert.Single(fourth).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 1, 29), Assert.Single(fifth).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 2, 5), Assert.Single(sixth).BaseInterval.Start);
        Assert.Empty(rejectedByWeekday);
        Assert.Empty(rejectedByMonthDay);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyBySetPositionSelectsLastWeekday()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260130\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=3\n"));

        var january = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var february = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var march = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(january);
        Assert.Single(february);
        Assert.Single(march);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyBySetPositionSupportsPositivePositionsAndExcludesPreStartMatches()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260106\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,TU;BYSETPOS=1,2;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 6), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 2), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 3), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Single(second);
        Assert.Single(third);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyBySetPositionAppliesAfterIntersectingSelectorsAndDeduplicates()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260101\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=1;BYDAY=MO,TU,WE,TH,FR,SA,SU;BYSETPOS=1,-1;COUNT=2\n"));

        var first = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(first);
        Assert.Single(second);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyBySetPositionSkipsMissingPositionsWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260330\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=5MO;BYSETPOS=-1;COUNT=2\n"));

        var missingApril = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 6, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 8, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(missingApril);
        Assert.Single(second);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyBySetPositionCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000131\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=4800\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 31), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyBySetPositionMustSelectStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=MONTHLY;BYDAY=MO;BYSETPOS=-1\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyCombinedByDayAndByMonthDayCountAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000101\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=1;BYDAY=MO,TU,WE,TH,FR,SA,SU;INTERVAL=2;COUNT=2400\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 11, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 11, 1), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyCombinedCountExcludesEarlierStartMonthMatchesInLaterPeriods()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260119\n" +
            "RRULE:FREQ=MONTHLY;BYMONTHDAY=5,12,19,26;BYDAY=MO,TH;COUNT=4\n"));

        var fourthOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 19), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(fourthOccurrence);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyFifthWeekdaySkipsMonthsWithoutThatOrdinalWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260330\nRRULE:FREQ=MONTHLY;BYDAY=5MO;COUNT=2\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var missingApril = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 6, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 8, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 3, 30), Assert.Single(start).BaseInterval.Start);
        Assert.Empty(missingApril);
        Assert.Equal(new DateTime(2026, 6, 29), Assert.Single(second).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyIntervalCountsMonthsAndUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260228\n" +
            "RRULE:FREQ=MONTHLY;INTERVAL=2;UNTIL=20260628\n"));

        var february = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var april = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var june = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 6, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var august = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 8, 28), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 28), Assert.Single(february).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 4, 28), Assert.Single(april).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 6, 28), Assert.Single(june).BaseInterval.Start);
        Assert.Empty(august);
    }

    [Fact]
    public async Task MonthlyIntervalSkipsMissingDatesWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260131\nRRULE:FREQ=MONTHLY;INTERVAL=3;COUNT=3\n"));

        var april = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 4, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var july = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 7, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var october = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 10, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var nextJanuary = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(april);
        Assert.Equal(new DateTime(2026, 7, 31), Assert.Single(july).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 10, 31), Assert.Single(october).BaseInterval.Start);
        Assert.Empty(nextJanuary);
    }

    [Fact]
    public async Task MonthlyExceptionsAndAdditionalDatesApplyToSkippedMonthDays()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240131\nRRULE:FREQ=MONTHLY;COUNT=2\n" +
            "RDATE;VALUE=DATE:20240229,20240331\nEXDATE;VALUE=DATE:20240331\n"));

        var leapDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(leapDate).BaseInterval.Start);
        Assert.Empty(excluded);
    }

    [Fact]
    public async Task MonthlyLongOccurrencesRespectCandidateLimits()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20100101\nDURATION:P70000D\nRRULE:FREQ=MONTHLY\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2200, 3, 1), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task MonthlyLongOccurrenceCanOverlapADayWithoutARecurrenceStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240131\nDURATION:P32D\nRRULE:FREQ=MONTHLY;COUNT=3\n"));

        var overlap = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var laterOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 1, 31), Assert.Single(overlap).BaseInterval.Start);
        Assert.Equal(new DateTime(2024, 3, 31), Assert.Single(laterOccurrence).BaseInterval.Start);
    }

    [Fact]
    public async Task MonthlyDay29SkipsNonLeapFebruaryWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240129\nRRULE:FREQ=MONTHLY;COUNT=14\n"));

        var leapFebruary = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var nonLeapFebruary = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var lastOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 4, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(leapFebruary).BaseInterval.Start);
        Assert.Empty(nonLeapFebruary);
        Assert.Equal(new DateTime(2025, 3, 29), Assert.Single(lastOccurrence).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task MonthlyDay29CountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000129\nRRULE:FREQ=MONTHLY;COUNT=4498\n"));

        var finalCountedDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var datePastCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2000, 1, 29), Assert.Single(finalCountedDate).BaseInterval.Start);
        Assert.Empty(datePastCount);
    }

    [Fact]
    public async Task MonthlyLargeIntervalDoesNotOverflow()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260228\nRRULE:FREQ=MONTHLY;INTERVAL=2147483647;COUNT=2\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var later = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 28), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Empty(later);
    }

    [Theory]
    [InlineData(2024, 12, 25, true)]
    [InlineData(2025, 12, 25, false)]
    [InlineData(2026, 12, 25, true)]
    [InlineData(2028, 12, 25, true)]
    [InlineData(2030, 12, 25, false)]
    public async Task ExpandsYearlyAllDaySeriesWithIntervalAndCount(
        int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20241225\nRRULE:FREQ=YEARLY;INTERVAL=2;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            Assert.Equal(new DateTime(year, month, day), result[0].BaseInterval.Start);
        }
    }

    [Fact]
    public async Task YearlyLeapDaySkipsNonLeapYearsWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240229\nRRULE:FREQ=YEARLY;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var nonLeapYear = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2032, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2036, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Empty(nonLeapYear);
        Assert.Single(second);
        Assert.Single(third);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyUntilIsInclusiveForLeapDaySeries()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240229\nRRULE:FREQ=YEARLY;UNTIL=20280229\n"));

        var untilDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2032, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(untilDate);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task YearlyLeapDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000229\nRRULE:FREQ=YEARLY;COUNT=98\n"));

        var lastCountedLeapYear = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2004, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(lastCountedLeapYear);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthExpandsSelectedMonthsAndCountsOccurrences()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\nRRULE:FREQ=YEARLY;BYMONTH=1,3,9;COUNT=4\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 9, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var fourth = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 15), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 15), Assert.Single(second).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 9, 15), Assert.Single(third).BaseInterval.Start);
        Assert.Equal(new DateTime(2027, 1, 15), Assert.Single(fourth).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthCountsAcrossIntervalAndUntilIsInclusive()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;INTERVAL=2;UNTIL=20280315\n"));

        var finalDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var outsideInterval = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var afterUntil = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2030, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2028, 3, 15), Assert.Single(finalDate).BaseInterval.Start);
        Assert.Empty(outsideInterval);
        Assert.Empty(afterUntil);
    }

    [Fact]
    public async Task YearlyByMonthIntervalCountCountsOnlySelectedMonthOccurrences()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;INTERVAL=2;COUNT=3\n"));

        var first = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 1, 15), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 3, 15), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 15), Assert.Single(first).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 15), Assert.Single(second).BaseInterval.Start);
        Assert.Equal(new DateTime(2028, 1, 15), Assert.Single(third).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthSkipsInvalidMonthDaysWithoutConsumingCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240229\nRRULE:FREQ=YEARLY;BYMONTH=2,3;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var march = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var nextMarch = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2024, 3, 29), Assert.Single(march).BaseInterval.Start);
        Assert.Equal(new DateTime(2025, 3, 29), Assert.Single(nextMarch).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthDoesNotCountSelectedMonthsBeforeStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240229\nRRULE:FREQ=YEARLY;BYMONTH=1,2,3;COUNT=2\n"));

        var beforeStart = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 1, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(beforeStart);
        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(start).BaseInterval.Start);
        Assert.Equal(new DateTime(2024, 3, 29), Assert.Single(second).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000229\nRRULE:FREQ=YEARLY;BYMONTH=2,3;COUNT=497\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 3, 29), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthMustIncludeStartMonth()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=YEARLY;BYMONTH=3\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 2, 27), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task YearlyByMonthDaySelectsAllMonthsAndSkipsMissingDates()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260131\nRRULE:FREQ=YEARLY;BYMONTHDAY=31;COUNT=4\n"));

        var january = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var february = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var march = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var july = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 7, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 10, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(january);
        Assert.Empty(february);
        Assert.Single(march);
        Assert.Single(july);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthAndByMonthDayUseTheirIntersection()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240229\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=2,3;BYMONTHDAY=-1;COUNT=3\n"));

        var leapFebruary = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var march = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var nextFebruary = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 3, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(leapFebruary);
        Assert.Single(march);
        Assert.Single(nextFebruary);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthDayDoesNotCountSelectedDatesBeforeStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260228\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,2;BYMONTHDAY=1,-1;COUNT=2\n"));

        var secondOccurrence = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(secondOccurrence);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000131\n" +
            "RRULE:FREQ=YEARLY;BYMONTHDAY=1,-1;INTERVAL=2;COUNT=4799\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1998, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1998, 12, 31), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByMonthDayMustIncludeStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260115\nRRULE:FREQ=YEARLY;BYMONTHDAY=16\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 15), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task YearlyByDaySelectsWeekdaysAcrossTheYear()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\nRRULE:FREQ=YEARLY;BYDAY=MO,WE;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 7), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 14), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Single(second);
        Assert.Single(third);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByDaySupportsOrdinalsWithinSelectedMonths()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=1MO,-1FR;COUNT=3\n"));

        var firstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var lastFriday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var nextFirstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 27), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(firstMonday);
        Assert.Single(lastFriday);
        Assert.Single(nextFirstMonday);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByDayOrdinalsWithoutByMonthUseYearScope()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=YEARLY;BYDAY=1MO,-1FR;COUNT=3\n"));

        var firstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var lastFriday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 12, 25), TimeZoneInfo.Utc, CancellationToken.None);
        var nextFirstMonday = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 1, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2027, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(firstMonday);
        Assert.Single(lastFriday);
        Assert.Single(nextFirstMonday);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByDayAndByMonthDayUseTheirIntersection()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1;BYMONTHDAY=1,5,12,19,26;BYDAY=MO;COUNT=3\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var second = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 12), TimeZoneInfo.Utc, CancellationToken.None);
        var third = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 19), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 1, 26), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Single(second);
        Assert.Single(third);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyBySetPositionSelectsAcrossTheWholeYear()
    {
        var firstMonday = Calendar(Event("first-monday",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=MO;BYSETPOS=1;COUNT=2\n"));
        var lastMonday = Calendar(Event("last-monday",
            "DTSTART;VALUE=DATE:20260330\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=MO;BYSETPOS=-1;COUNT=2\n"));

        var first = await Query(ResponseHandler(firstMonday)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);
        var nextFirst = await Query(ResponseHandler(firstMonday)).QueryAsync(
            Account(), new DateOnly(2027, 1, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var last = await Query(ResponseHandler(lastMonday)).QueryAsync(
            Account(), new DateOnly(2026, 3, 30), TimeZoneInfo.Utc, CancellationToken.None);
        var nextLast = await Query(ResponseHandler(lastMonday)).QueryAsync(
            Account(), new DateOnly(2027, 3, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var unselected = await Query(ResponseHandler(lastMonday)).QueryAsync(
            Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 1, 5), Assert.Single(first).BaseInterval.Start);
        Assert.Equal(new DateTime(2027, 1, 4), Assert.Single(nextFirst).BaseInterval.Start);
        Assert.Equal(new DateTime(2026, 3, 30), Assert.Single(last).BaseInterval.Start);
        Assert.Equal(new DateTime(2027, 3, 29), Assert.Single(nextLast).BaseInterval.Start);
        Assert.Empty(unselected);
    }

    [Fact]
    public async Task YearlyBySetPositionMustSelectStartDate()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=1,3;BYDAY=MO;BYSETPOS=-1\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task YearlyBySetPositionCountSkipsMissingDatesAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("leap-day",
            "DTSTART;VALUE=DATE:16000229\n" +
            "RRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=29;BYSETPOS=1,-1;COUNT=97\n"));

        var finalCountedDate = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1996, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1996, 2, 29), Assert.Single(finalCountedDate).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000103\nRRULE:FREQ=YEARLY;BYDAY=MO;COUNT=20871\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 12, 27), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 3), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 12, 27), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyOrdinalByDayCountRemainsCorrectAcrossGregorianCycle()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:16000103\nRRULE:FREQ=YEARLY;BYDAY=1MO;COUNT=400\n"));

        var lastCounted = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(1999, 1, 4), TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2000, 1, 3), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(1999, 1, 4), Assert.Single(lastCounted).BaseInterval.Start);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task YearlyByDayMustIncludeStartWeekday()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260105\nRRULE:FREQ=YEARLY;BYDAY=TU\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(
                Account(), new DateOnly(2026, 1, 5), TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task YearlyLongOccurrenceCanOverlapWithTheNextOccurrence()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20241231\nDURATION:P400D\nRRULE:FREQ=YEARLY;COUNT=2\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2025, 12, 31), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal([new DateTime(2024, 12, 31), new DateTime(2025, 12, 31)],
            result.Select(item => item.BaseInterval.Start));
    }

    [Fact]
    public async Task YearlyLargeIntervalDoesNotOverflow()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20261225\nRRULE:FREQ=YEARLY;INTERVAL=2147483647;COUNT=2\n"));

        var start = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 12, 25), TimeZoneInfo.Utc, CancellationToken.None);
        var later = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2028, 12, 25), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(start);
        Assert.Empty(later);
    }

    [Theory]
    [InlineData(2026, 2, 27, true)]
    [InlineData(2026, 2, 28, false)]
    [InlineData(2026, 3, 1, true)]
    [InlineData(2026, 3, 2, false)]
    [InlineData(2026, 3, 3, true)]
    [InlineData(2026, 3, 4, false)]
    [InlineData(2026, 3, 5, false)]
    public async Task UntilIncludesItsDateAndRespectsInterval(int year, int month, int day, bool expected)
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nRRULE:UNTIL=20260303;FREQ=DAILY;INTERVAL=2\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(year, month, day), DstZone(), CancellationToken.None);

        Assert.Equal(expected ? 1 : 0, result.Count);
        if (expected)
        {
            Assert.Equal(new DateTime(year, month, day), result[0].BaseInterval.Start);
        }
    }

    [Fact]
    public async Task LastOccurrenceCanContinueBeyondUntil()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nDURATION:P2D\nRRULE:FREQ=DAILY;UNTIL=20260228\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        var interval = Assert.Single(result).BaseInterval;
        Assert.Equal(new DateTime(2026, 2, 28), interval.Start);
        Assert.Equal(new DateTime(2026, 3, 2), interval.EndExclusive);
    }

    [Fact]
    public async Task UntilBetweenOccurrencesStopsAtThePreviousStart()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY;INTERVAL=2;UNTIL=20260302\n"));

        var included = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);
        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 3), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 3, 1), Assert.Single(included).BaseInterval.Start);
        Assert.Empty(excluded);
    }

    [Fact]
    public async Task UntilCanEqualStartOnLeapDay()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240229\nRRULE:FREQ=DAILY;UNTIL=20240229\n"));

        var included = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);
        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 3, 1), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(included).BaseInterval.Start);
        Assert.Empty(excluded);
    }

    [Fact]
    public async Task UntilBeforeStartFailsWithoutPartialResults()
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260302\nRRULE:FREQ=DAILY;UNTIL=20260301\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task ExcludedOccurrenceDoesNotExtendCount()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260228\nRRULE:FREQ=DAILY;COUNT=2\nEXDATE;VALUE=DATE:20260301\n"));

        var first = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 2, 28), TimeZoneInfo.Utc, CancellationToken.None);
        var excluded = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);
        var afterCount = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2026, 3, 2), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Single(first);
        Assert.Empty(excluded);
        Assert.Empty(afterCount);
    }

    [Fact]
    public async Task ExceptionDatesExcludeOccurrenceStartsNotDaysWithinAnOccurrence()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nDURATION:P3D\nRRULE:FREQ=DAILY;COUNT=4\n" +
            "EXDATE;VALUE=DATE:20260227,20260302\nEXDATE;VALUE=DATE:20260227\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal([new DateTime(2026, 2, 28), new DateTime(2026, 3, 1)],
            result.Select(item => item.BaseInterval.Start));
    }

    [Fact]
    public async Task ExceptionDateCanRemoveTheInitialOccurrence()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260228\nDURATION:P3D\nRRULE:FREQ=DAILY;COUNT=1\nEXDATE;VALUE=DATE:20260228\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(result);
    }

    [Fact]
    public async Task ExceptionAtUntilDoesNotRemoveAnEarlierOverlappingOccurrence()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nDURATION:P2D\nRRULE:FREQ=DAILY;UNTIL=20260301\n" +
            "EXDATE;VALUE=DATE:20260301\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 2, 28), Assert.Single(result).BaseInterval.Start);
    }

    [Theory]
    [InlineData("COUNT=1")]
    [InlineData("UNTIL=20260227")]
    public async Task AdditionalDatesAreUnionedDeduplicatedAndExcludedAfterRuleEnd(string end)
    {
        var calendar = Calendar(Event("series",
            $"DTSTART;VALUE=DATE:20260227\nDURATION:P3D\nRRULE:FREQ=DAILY;{end}\n" +
            "RDATE;VALUE=DATE:20260301,20260227,20260228\nRDATE;VALUE=DATE:20260301\n" +
            "EXDATE;VALUE=DATE:20260228\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal([new DateTime(2026, 2, 27), new DateTime(2026, 3, 1)],
            result.Select(item => item.BaseInterval.Start));
        Assert.All(result, item => Assert.Equal(3, (item.BaseInterval.EndExclusive - item.BaseInterval.Start).TotalDays));
    }

    [Fact]
    public async Task AdditionalOccurrenceBeforeStartCanOverlapSelectedDay()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260305\nDURATION:P3D\nRRULE:FREQ=DAILY;COUNT=1\n" +
            "RDATE;VALUE=DATE:20260228\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        var occurrence = Assert.Single(result).BaseInterval;
        Assert.Equal(new DateTime(2026, 2, 28), occurrence.Start);
        Assert.Equal(new DateTime(2026, 3, 3), occurrence.EndExclusive);
    }

    [Fact]
    public async Task OccurrenceLimitCountsUnionWithoutDuplicates()
    {
        const string series = "DTSTART;VALUE=DATE:20100101\nDURATION:P4000D\nRRULE:FREQ=DAILY;INTERVAL=2\n";
        var baseline = await Query(ResponseHandler(Calendar(Event("series", series))))
            .QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);
        Assert.Equal(2000, baseline.Count);
        var duplicate = baseline[^1].BaseInterval.Start.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var missing = baseline[^1].BaseInterval.Start.Date == Day.ToDateTime(TimeOnly.MinValue)
            ? "20260228" : "20260301";
        var duplicateCalendar = Calendar(Event("series", series + $"RDATE;VALUE=DATE:{duplicate}\n"));
        var extraCalendar = Calendar(Event("series", series + $"RDATE;VALUE=DATE:{duplicate},{missing}\n"));

        var result = await Query(ResponseHandler(duplicateCalendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(extraCalendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal(2000, result.Count);
    }

    [Theory]
    [InlineData(10000, true)]
    [InlineData(10001, false)]
    public async Task AdditionalDateCountIsBoundedAcrossProperties(int count, bool accepted)
    {
        var dates = string.Join(",", Enumerable.Repeat("20260301", 9999));
        var remaining = string.Join(",", Enumerable.Repeat("20260301", count - 9999));
        var calendar = Calendar(Event("series", "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY;COUNT=1\n" +
            $"RDATE;VALUE=DATE:{dates}\nRDATE;VALUE=DATE:{remaining}\n"));

        if (accepted)
        {
            Assert.Single(await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
        }
    }

    [Theory]
    [InlineData("RDATE:20260301\n")]
    [InlineData("RDATE;VALUE=DATE:20260230\n")]
    [InlineData("RDATE;VALUE=DATE:20260301,\n")]
    [InlineData("RDATE;VALUE=DATE:20260301T000000Z\n")]
    [InlineData("RDATE;VALUE=PERIOD:20260301T000000Z/20260302T000000Z\n")]
    [InlineData("RDATE;VALUE=DATE;VALUE=DATE:20260301\n")]
    public async Task InvalidAdditionalDatesFailWithoutPartialResults(string dates)
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY\n" + dates));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData("RDATE;VALUE=DATE;TZID=Example/Zone:20260301\n")]
    [InlineData("RDATE;VALUE=DATE;X-EXTENSION=1:20260301\n")]
    public async Task UnsupportedAdditionalDateParametersFailWithoutPartialResults(string dates)
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY\n" + dates));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task OccurrenceLimitCountsOnlyNonExcludedOccurrences()
    {
        const string series = "DTSTART;VALUE=DATE:20100101\nDURATION:P2001D\nRRULE:FREQ=DAILY\n";
        var calendar = Calendar(Event("series", series + "EXDATE;VALUE=DATE:20260301\n"));
        var unrelated = Calendar(Event("series", series + "EXDATE;VALUE=DATE:20100101\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(unrelated)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));

        Assert.Equal(2000, result.Count);
        Assert.Equal(new DateTime(2026, 2, 28), result[^1].BaseInterval.Start);
    }

    [Theory]
    [InlineData(10000, true)]
    [InlineData(10001, false)]
    public async Task ExceptionDateCountIsBoundedAcrossProperties(int count, bool accepted)
    {
        var dates = string.Join(",", Enumerable.Repeat("20260301", 9999));
        var remaining = string.Join(",", Enumerable.Repeat("20260301", count - 9999));
        var calendar = Calendar(Event("series", "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY\n" +
            $"EXDATE;VALUE=DATE:{dates}\nEXDATE;VALUE=DATE:{remaining}\n"));

        if (accepted)
        {
            Assert.Empty(await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
        }
    }

    [Theory]
    [InlineData("EXDATE:20260301\n")]
    [InlineData("EXDATE;VALUE=DATE:20260230\n")]
    [InlineData("EXDATE;VALUE=DATE:20260301,\n")]
    [InlineData("EXDATE;VALUE=DATE:20260301T000000Z\n")]
    [InlineData("EXDATE;VALUE=DATE;VALUE=DATE:20260301\n")]
    public async Task InvalidExceptionDateFailsWithoutPartialResults(string exception)
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY\n" + exception));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData("EXDATE;VALUE=DATE;TZID=Example/Zone:20260301\n")]
    [InlineData("EXDATE;VALUE=DATE;X-EXTENSION=1:20260301\n")]
    public async Task UnsupportedExceptionParametersFailWithoutPartialResults(string exception)
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY\n" + exception));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task IncludesEveryOverlappingOccurrenceWithExclusiveEnds()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260226\nDTEND;VALUE=DATE:20260301\nRRULE:FREQ=DAILY;COUNT=4\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal([new DateTime(2026, 2, 27), new DateTime(2026, 2, 28), new DateTime(2026, 3, 1)],
            result.Select(item => item.BaseInterval.Start));
        Assert.All(result, item => Assert.Equal(3, (item.BaseInterval.EndExclusive - item.BaseInterval.Start).TotalDays));
    }

    [Fact]
    public async Task IncludesLastCountedOccurrenceAfterItsStartDay()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nDURATION:P5D\nRRULE:FREQ=DAILY;COUNT=1\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        var interval = Assert.Single(result).BaseInterval;
        Assert.Equal(new DateTime(2026, 2, 27), interval.Start);
        Assert.Equal(new DateTime(2026, 3, 4), interval.EndExclusive);
    }

    [Fact]
    public async Task ComputesOldOpenEndedSeriesWithoutIteratingFromItsStart()
    {
        var calendar = Calendar(Event("series", "DTSTART;VALUE=DATE:19000101\nRRULE:FREQ=DAILY\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2026, 3, 1), Assert.Single(result).BaseInterval.Start);
    }

    [Fact]
    public async Task DailySeriesIncludesLeapDayAndExplicitValueType()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20240228\nRRULE;VALUE=RECUR:FREQ=DAILY;COUNT=3\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(
            Account(), new DateOnly(2024, 2, 29), TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(new DateTime(2024, 2, 29), Assert.Single(result).BaseInterval.Start);
    }

    [Fact]
    public void RecurrenceEndOutsideDateRangeFailsExplicitly()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:99991229\nDURATION:P2D\nRRULE:FREQ=DAILY\n"));
        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", calendar).ReadEventFields());
        var rule = Assert.Single(fields.Source.Properties, property => property.Name == "RRULE");
        var recurrence = ICalendarDateRecurrence.Parse(rule);
        var interval = ICalendarEventBaseInterval.Create(fields);

        Assert.Throws<InvalidDataException>(() =>
            recurrence.OnDay(interval, new DateOnly(9999, 12, 30), 2000, CancellationToken.None));
    }

    [Fact]
    public void ExcludedOccurrenceDoesNotRequireRepresentableEnd()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:99991229\nDURATION:P2D\nRRULE:FREQ=DAILY\nEXDATE;VALUE=DATE:99991230\n"));
        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", calendar).ReadEventFields());
        var rule = Assert.Single(fields.Source.Properties, property => property.Name == "RRULE");
        var recurrence = ICalendarDateRecurrence.Parse(rule);
        var exclusions = ICalendarDateRecurrence.ReadDates(fields, "EXDATE", CancellationToken.None);

        var result = recurrence.OnDay(ICalendarEventBaseInterval.Create(fields), new DateOnly(9999, 12, 30),
            2000, CancellationToken.None, exclusions);

        Assert.Equal(new DateTime(9999, 12, 29), Assert.Single(result).Start);
    }

    [Fact]
    public void AdditionalOccurrenceOutsideDateRangeFailsUnlessExcluded()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:99991228\nDURATION:P2D\nRRULE:FREQ=DAILY;COUNT=1\n" +
            "RDATE;VALUE=DATE:99991230\nEXDATE;VALUE=DATE:99991230\n"));
        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", calendar).ReadEventFields());
        var rule = Assert.Single(fields.Source.Properties, property => property.Name == "RRULE");
        var recurrence = ICalendarDateRecurrence.Parse(rule);
        var interval = ICalendarEventBaseInterval.Create(fields);
        var additions = ICalendarDateRecurrence.ReadDates(fields, "RDATE", CancellationToken.None);
        var exclusions = ICalendarDateRecurrence.ReadDates(fields, "EXDATE", CancellationToken.None);

        Assert.Throws<InvalidDataException>(() =>
            recurrence.OnDay(interval, new DateOnly(9999, 12, 30), 2000, CancellationToken.None, null, additions));
        Assert.Empty(recurrence.OnDay(interval, new DateOnly(9999, 12, 30), 2000, CancellationToken.None, exclusions, additions));
    }

    [Fact]
    public async Task LoadedRecurringEventsKeepTheirLocationAndSeparateOccurrences()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260228\nDURATION:P2D\nRRULE:FREQ=DAILY\nSUMMARY:Daily\nLOCATION:Room 1\n"));
        var query = Query(ResponseHandler(calendar));
        var loader = new CalDavDayLoader(query.QueryAsync);

        var result = await loader.LoadAsync([Account()], Day, TimeZoneInfo.Utc, CancellationToken.None);

        var first = new DateTime(2026, 2, 28).ToString("d", System.Globalization.CultureInfo.CurrentCulture);
        var second = new DateTime(2026, 3, 1).ToString("d", System.Globalization.CultureInfo.CurrentCulture);
        Assert.Equal([$"Ganztägig (Beginn: {first}) · Daily (Personal)\nOrt: Room 1",
            $"Ganztägig (Beginn: {second}) · Daily (Personal)\nOrt: Room 1"], result);
    }

    [Fact]
    public async Task LoadedUtcTimedSeriesDisplaysOccurrenceTimeAndLocation()
    {
        var calendar = Calendar(Event("series",
            "DTSTART:20260301T120000Z\nDURATION:PT90M\nRRULE:FREQ=DAILY;COUNT=1\n" +
            "SUMMARY:Daily\nLOCATION:Room 1\n"));
        var loader = new CalDavDayLoader(Query(ResponseHandler(calendar)).QueryAsync);

        var result = await loader.LoadAsync([Account()], Day, TimeZoneInfo.Utc, CancellationToken.None);

        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero).ToString(
            "g", CultureInfo.CurrentCulture);
        var end = new DateTimeOffset(2026, 3, 1, 13, 30, 0, TimeSpan.Zero).ToString(
            "g", CultureInfo.CurrentCulture);
        Assert.Equal([$"{start} – {end} · Daily (Personal)\nOrt: Room 1"], result);
    }

    [Fact]
    public async Task RejectsExcessiveOverlappingOccurrencesWithoutPartialResults()
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20100101\nDURATION:P3000D\nRRULE:FREQ=DAILY\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Fact]
    public async Task AcceptsExactlyTheOccurrenceLimit()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20100101\nDURATION:P2000D\nRRULE:FREQ=DAILY\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Equal(2000, result.Count);
        Assert.Equal(new DateTime(2026, 3, 1), result[^1].BaseInterval.Start);
    }

    [Fact]
    public async Task CancelledSupportedSeriesIsNotDisplayed()
    {
        var calendar = Calendar(Event("series",
            "DTSTART;VALUE=DATE:20260227\nRRULE:FREQ=DAILY\nSTATUS:CANCELLED\n"));

        var result = await Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData("RRULE:FREQ=HOURLY\n")]
    [InlineData("RRULE:FREQ=DAILY;BYMONTHDAY=15\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYMONTHDAY=15\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTH=2\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=MO;BYSETPOS=1\n")]
    [InlineData("RRULE:FREQ=WEEKLY;WKST=SU\n")]
    [InlineData("RRULE:FREQ=DAILY;BYDAY=MO\n")]
    [InlineData("RDATE;VALUE=DATE:20260301\n")]
    [InlineData("EXDATE;VALUE=DATE:20260301\n")]
    [InlineData("RRULE;X-EXTENSION=1:FREQ=DAILY\n")]
    public async Task UnsupportedAllDayRecurrenceFailsWithoutPartialResults(string recurrence)
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260227\n" + recurrence));

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(ResponseHandler(calendar)).QueryAsync(Account(), Day, TimeZoneInfo.Utc, CancellationToken.None));
    }

    [Theory]
    [InlineData("RRULE:FREQ=DAILY;COUNT=0\n")]
    [InlineData("RRULE:FREQ=DAILY;INTERVAL=0\n")]
    [InlineData("RRULE:FREQ=MONTHLY;INTERVAL=0\n")]
    [InlineData("RRULE:FREQ=YEARLY;INTERVAL=0\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=0\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=13\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=2,2\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTH=2;BYMONTH=3\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=0\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=32\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=-32\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYMONTHDAY=15,15\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=0;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=32;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=-32;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=1,1;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYSETPOS=1\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYSETPOS=1\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYSETPOS=367;BYMONTH=1\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYSETPOS=-367;BYMONTH=1\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTHDAY=0\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTHDAY=32\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTHDAY=-32\n")]
    [InlineData("RRULE:FREQ=YEARLY;BYMONTHDAY=15,15\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYDAY=0MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYDAY=54MO\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYDAY=1XX\n")]
    [InlineData("RRULE:FREQ=MONTHLY;BYDAY=MO,MO\n")]
    [InlineData("RRULE:FREQ=DAILY;COUNT=2147483648\n")]
    [InlineData("RRULE:FREQ=DAILY;COUNT=2;COUNT=3\n")]
    [InlineData("RRULE:FREQ=DAILY;UNTIL=20260230\n")]
    [InlineData("RRULE:FREQ=DAILY;UNTIL=20260301T000000Z\n")]
    [InlineData("RRULE:FREQ=DAILY;UNTIL=20260301;UNTIL=20260302\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=MO\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=FR,FR\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=1FR\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=MO;BYDAY=WE\n")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=MO,,WE\n")]
    [InlineData("RRULE:FREQ=DAILY;COUNT=1;UNTIL=20260301\n")]
    [InlineData("RRULE:INTERVAL=2\n")]
    [InlineData("RRULE:FREQ=DAILY;\n")]
    [InlineData("RRULE;VALUE=TEXT:FREQ=DAILY\n")]
    [InlineData("RRULE;VALUE=RECUR;VALUE=RECUR:FREQ=DAILY\n")]
    [InlineData("RRULE:FREQ=DAILY\nRRULE:FREQ=DAILY\n")]
    public async Task InvalidAllDayRecurrenceFailsWithoutPartialResults(string recurrence)
    {
        var calendar = Calendar(Event("valid", "DTSTART;VALUE=DATE:20260301\n"),
            Event("series", "DTSTART;VALUE=DATE:20260227\n" + recurrence));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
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
