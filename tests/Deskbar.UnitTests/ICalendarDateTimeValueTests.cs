using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarDateTimeValueTests
{
    [Theory]
    [InlineData("DTSTART;VALUE=DATE:20240229", "Date", 2024, 2, 29, 0, 0, 0, null)]
    [InlineData("DTEND;VALUE=\"date-time\":20260301T093015Z", "Utc", 2026, 3, 1, 9, 30, 15, null)]
    [InlineData("DTSTART:20260329T023000", "Floating", 2026, 3, 29, 2, 30, 0, null)]
    [InlineData("RECURRENCE-ID;TZID=\"Example/Zone\":20261025T023000", "Zoned", 2026, 10, 25, 2, 30, 0, "Example/Zone")]
    [InlineData("DTSTART;X-OTHER=\"a;b\",\"c;d\";TZID=\"Custom^'zone^^^nname^x\":20260301T120000", "Zoned", 2026, 3, 1, 12, 0, 0, "Custom\"zone^\nname^x")]
    public void ReadsDateFormsWithoutResolvingTimeZones(
        string line, string kind, int year, int month, int day,
        int hour, int minute, int second, string? timeZone)
    {
        var source = EventWith(line);

        var result = ICalendarDateTimeValue.Parse(source.Properties[2]);

        Assert.Equal(kind, result.Kind.ToString());
        Assert.Equal(new DateTime(year, month, day, hour, minute, second,
            kind == "Utc" ? DateTimeKind.Utc : DateTimeKind.Unspecified), result.Value);
        Assert.Equal(kind == "Utc" ? DateTimeKind.Utc : DateTimeKind.Unspecified, result.Value.Kind);
        Assert.Equal(timeZone, result.TimeZoneId);
    }

    [Theory]
    [InlineData("DTSTART:20240229")]
    [InlineData("DTSTART;VALUE=DATE:20230229")]
    [InlineData("DTSTART;VALUE=DATE:20260301T120000")]
    [InlineData("DTSTART:20260301T120000+0100")]
    [InlineData("DTSTART:20260301T120060Z")]
    [InlineData("DTSTART;VALUE=TEXT:20260301")]
    [InlineData("DTSTART;VALUE=DATE;VALUE=DATE:20260301")]
    [InlineData("DTSTART;VALUE=DATE,DATE:20260301")]
    [InlineData("DTSTART;TZID=A;TZID=B:20260301T120000")]
    [InlineData("DTSTART;TZID=A,B:20260301T120000")]
    [InlineData("DTSTART;TZID=:20260301T120000")]
    [InlineData("DTSTART;TZID=Zone;VALUE=DATE:20260301")]
    [InlineData("DTSTART;TZID=Zone:20260301T120000Z")]
    [InlineData("DTSTART:20260301T120000,20260302T120000")]
    [InlineData("RDATE:20260301T120000")]
    public void RejectsUnsupportedOrInvalidDateProperties(string line)
    {
        var source = EventWith(line);

        Assert.Throws<InvalidDataException>(() => ICalendarDateTimeValue.Parse(source.Properties[2]));
    }

    [Fact]
    public void RejectsMalformedParametersEvenForManuallyConstructedProperties()
    {
        var property = new ICalendarSourceProperty("DTSTART", ";TZID=\"unfinished", "20260301T120000");

        Assert.Throws<InvalidDataException>(() => ICalendarDateTimeValue.Parse(property));
    }

    private static ICalendarEventSource EventWith(string property) =>
        Assert.Single(ICalendarEventSourceReader.Read(
            $"BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n{property}\nEND:VEVENT\nEND:VCALENDAR\n"));
}
