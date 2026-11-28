using System.Globalization;
using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarEventBaseIntervalTests
{
    [Theory]
    [InlineData("DTSTART;VALUE=DATE:20240229\n", "2024-02-29T00:00:00", "2024-03-01T00:00:00")]
    [InlineData("DTSTART;VALUE=DATE:20260228\nDTEND;VALUE=DATE:20260303\n", "2026-02-28T00:00:00", "2026-03-03T00:00:00")]
    [InlineData("DTSTART;VALUE=DATE:20260227\nDURATION:P1W\n", "2026-02-27T00:00:00", "2026-03-06T00:00:00")]
    public void AllDayIntervalsHaveExclusiveEnd(string properties, string expectedStart, string expectedEnd)
    {
        var interval = ReadInterval(properties);

        Assert.Equal(ICalendarDateTimeKind.Date, interval.Kind);
        Assert.Equal(DateTime.ParseExact(expectedStart, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), interval.Start);
        Assert.Equal(DateTime.ParseExact(expectedEnd, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), interval.EndExclusive);
        Assert.Equal(DateTimeKind.Unspecified, interval.Start.Kind);
        Assert.False(interval.IsInstant);
    }

    [Theory]
    [InlineData("DTSTART:20260301T120000Z\nDTEND:20260302T013000Z\n", "2026-03-02T01:30:00Z")]
    [InlineData("DTSTART:20260301T120000Z\nDURATION:P1DT2H30M\n", "2026-03-02T14:30:00Z")]
    [InlineData("DTSTART:20260301T120000Z\nDURATION:PT24H\n", "2026-03-02T12:00:00Z")]
    public void UtcIntervalsUseExplicitEndOrDuration(string properties, string expectedEnd)
    {
        var interval = ReadInterval(properties);

        Assert.Equal(ICalendarDateTimeKind.Utc, interval.Kind);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), interval.Start);
        Assert.Equal(DateTime.ParseExact(expectedEnd, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), interval.EndExclusive);
        Assert.Equal(DateTimeKind.Utc, interval.EndExclusive.Kind);
        Assert.False(interval.IsInstant);
    }

    [Fact]
    public void TimedEventWithoutEndOrDurationIsAnInstant()
    {
        var interval = ReadInterval("DTSTART:20260301T120000Z\n");

        Assert.True(interval.IsInstant);
        Assert.Equal(interval.Start, interval.EndExclusive);
    }

    [Theory]
    [InlineData("DTSTART;VALUE=DATE:20260301\nDTEND;VALUE=DATE:20260301\n")]
    [InlineData("DTSTART:20260301T120000Z\nDTEND:20260301T115959Z\n")]
    [InlineData("DTSTART:20260301T120000Z\nDTEND:20260301T120000Z\n")]
    [InlineData("DTSTART;VALUE=DATE:20260301\nDTEND:20260302T120000Z\n")]
    [InlineData("DTSTART:20260301T120000Z\nDTEND;VALUE=DATE:20260302\n")]
    [InlineData("DTSTART;VALUE=DATE:99991231\n")]
    [InlineData("DTSTART:99991231T235959Z\nDURATION:PT1S\n")]
    [InlineData("DTSTART:20260301T120000Z\nDURATION:P2147483647D\n")]
    public void RejectsInvalidOrUnrepresentableIntervals(string properties)
    {
        Assert.Throws<InvalidDataException>(() => ReadInterval(properties));
    }

    [Theory]
    [InlineData("DTSTART:20260301T120000\n")]
    [InlineData("DTSTART;TZID=Example/Zone:20260301T120000\nDURATION:P1D\n")]
    [InlineData("DTSTART:20260301T120000Z\nDTEND:20260301T130000\n")]
    [InlineData("DTSTART:20260301T120000Z\nDTEND;TZID=Example/Zone:20260301T130000\n")]
    public void DoesNotGuessUnresolvedTimeZones(string properties)
    {
        Assert.Throws<NotSupportedException>(() => ReadInterval(properties));
    }

    [Fact]
    public void MissingStartCannotBeTurnedIntoAnInterval()
    {
        Assert.Throws<InvalidOperationException>(() => ReadInterval("DURATION:P1D\n"));
    }

    [Fact]
    public void BaseIntervalRetainsRecurrenceSourceWithoutExpandingIt()
    {
        var interval = ReadInterval("DTSTART:20260301T120000Z\nDURATION:PT1H\nRRULE:FREQ=DAILY;COUNT=3\n");

        Assert.Equal(new DateTime(2026, 3, 1, 13, 0, 0, DateTimeKind.Utc), interval.EndExclusive);
        Assert.Contains(interval.Fields.Source.Properties, property => property.Name == "RRULE");
    }

    private static ICalendarEventBaseInterval ReadInterval(string properties)
    {
        var data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            properties + "END:VEVENT\nEND:VCALENDAR\n";
        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", data).ReadEventFields());
        return ICalendarEventBaseInterval.Create(fields);
    }
}
