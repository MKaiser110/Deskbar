using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarEventDurationTests
{
    [Theory]
    [InlineData("P1W", 7, 0, false)]
    [InlineData("+P2D", 2, 0, false)]
    [InlineData("P2DT3H4M5S", 2, 11045, true)]
    [InlineData("PT24H", 0, 86400, true)]
    [InlineData("PT90M", 0, 5400, true)]
    [InlineData("PT1S", 0, 1, true)]
    [InlineData("P0DT0H0M1S", 0, 1, true)]
    [InlineData("P2147483647D", int.MaxValue, 0, false)]
    [InlineData("P306783378W", 2147483646, 0, false)]
    [InlineData("PT922337203685S", 0, 922337203685, true)]
    public void PreservesCalendarDaysAndExactClockTime(string text, int days, long seconds, bool hasTime)
    {
        var duration = ICalendarEventDuration.Parse(new ICalendarSourceProperty("DURATION", null, text));

        Assert.Equal(days, duration.CalendarDays);
        Assert.Equal(TimeSpan.FromTicks(seconds * TimeSpan.TicksPerSecond), duration.ClockTime);
        Assert.Equal(hasTime, duration.HasTimePart);
    }

    [Theory]
    [InlineData("")]
    [InlineData("P")]
    [InlineData("PT")]
    [InlineData("P1DT")]
    [InlineData("P0D")]
    [InlineData("PT0S")]
    [InlineData("-P1D")]
    [InlineData("P1Y")]
    [InlineData("P1M")]
    [InlineData("P1W1D")]
    [InlineData("P1WT1H")]
    [InlineData("PT1H2S")]
    [InlineData("PT1M1H")]
    [InlineData("PT1H1H")]
    [InlineData("PT1.5H")]
    [InlineData("P1DT1Hgarbage")]
    [InlineData("P2147483648D")]
    [InlineData("P306783379W")]
    [InlineData("PT922337203686S")]
    [InlineData("PT999999999999999999999999H")]
    public void RejectsMalformedNonPositiveOrExcessiveDurations(string text)
    {
        Assert.Throws<InvalidDataException>(() =>
            ICalendarEventDuration.Parse(new ICalendarSourceProperty("DURATION", null, text)));
    }

    [Theory]
    [InlineData(";VALUE=TEXT")]
    [InlineData(";VALUE=DURATION;VALUE=DURATION")]
    [InlineData(";VALUE=DURATION,DURATION")]
    public void RejectsInvalidValueParameters(string parameters)
    {
        Assert.Throws<InvalidDataException>(() =>
            ICalendarEventDuration.Parse(new ICalendarSourceProperty("DURATION", parameters, "P1D")));
    }

    [Fact]
    public void SupportsExplicitDurationValueParameter()
    {
        var duration = ICalendarEventDuration.Parse(new ICalendarSourceProperty("DURATION", ";VALUE=\"duration\"", "P1D"));

        Assert.Equal(1, duration.CalendarDays);
    }

    [Fact]
    public void ResourceProjectionRetainsUnresolvedCalendarDuration()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            "DTSTART;TZID=Example/Zone:20260328T120000\nDURATION:P1DT2H\nEND:VEVENT\nEND:VCALENDAR\n";

        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", data).ReadEventFields());

        Assert.Equal(1, fields.Duration!.Value.CalendarDays);
        Assert.Equal(TimeSpan.FromHours(2), fields.Duration.Value.ClockTime);
        Assert.Equal("Example/Zone", fields.Start!.Value.TimeZoneId);
        Assert.Null(fields.End);
        Assert.Contains(fields.Source.Properties, property => property.Name == "DURATION" && property.Value == "P1DT2H");
    }

    [Theory]
    [InlineData("DTSTART:20260301T120000Z\nDTEND:20260301T130000Z\nDURATION:PT1H\n")]
    [InlineData("DTSTART:20260301T120000Z\nDURATION:PT1H\nDURATION:PT2H\n")]
    [InlineData("DTSTART;VALUE=DATE:20260301\nDURATION:PT24H\n")]
    [InlineData("DTSTART;VALUE=DATE:20260301\nDURATION:P1DT0H\n")]
    public void RejectsInvalidEventDurationRelationships(string properties)
    {
        var data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            properties + "END:VEVENT\nEND:VCALENDAR\n";

        Assert.Throws<InvalidDataException>(() => new CalDavResource("/calendar/a.ics", data).ReadEventFields());
    }

    [Fact]
    public void AllDayEventAcceptsWholeCalendarWeeks()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            "DTSTART;VALUE=DATE:20260301\nDURATION:P1W\nEND:VEVENT\nEND:VCALENDAR\n";

        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", data).ReadEventFields());

        Assert.Equal(7, fields.Duration!.Value.CalendarDays);
        Assert.False(fields.Duration.Value.HasTimePart);
    }

    [Fact]
    public void MissingStartRetainsUnanchoredDurationWithoutGuessing()
    {
        const string data = "BEGIN:VCALENDAR\nMETHOD:CANCEL\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            "DURATION:P1D\nEND:VEVENT\nEND:VCALENDAR\n";

        var fields = Assert.Single(new CalDavResource("/calendar/a.ics", data).ReadEventFields());

        Assert.Null(fields.Start);
        Assert.Equal(1, fields.Duration!.Value.CalendarDays);
    }
}
