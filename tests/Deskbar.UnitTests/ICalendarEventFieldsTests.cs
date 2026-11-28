using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarEventFieldsTests
{
    [Fact]
    public void ReadsMasterAndOverrideWithoutExpandingOrLosingOriginalProperties()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:series\\,one\nDTSTAMP:20260301T120000Z\n" +
            "SUMMARY;LANGUAGE=de:Termin\\, eins\nLOCATION;LANGUAGE=de:Gebäude A\\, Raum 3\\nEtage 2\n" +
            "DTSTART;TZID=Example/Zone:20260303T090000\n" +
            "DTEND;TZID=Example/Zone:20260303T100000\nRRULE:FREQ=WEEKLY;COUNT=4\n" +
            "END:VEVENT\nBEGIN:VEVENT\nUID:series\\,one\nDTSTAMP:20260302T120000Z\n" +
            "RECURRENCE-ID;TZID=Example/Zone:20260310T090000\nSTATUS:CANCELLED\n" +
            "END:VEVENT\nEND:VCALENDAR\n";
        var resource = new CalDavResource("/calendar/event.ics", data);

        var fields = resource.ReadEventFields();

        Assert.Equal(2, fields.Count);
        Assert.Equal("series\\,one", fields[0].Uid.Value);
        Assert.Equal("series,one", fields[0].UidText);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), fields[0].TimestampUtc);
        Assert.Equal(DateTimeKind.Utc, fields[0].TimestampUtc.Kind);
        Assert.Equal(new ICalendarSourceProperty("SUMMARY", ";LANGUAGE=de", "Termin\\, eins"), fields[0].Summary);
        Assert.Equal("Termin, eins", fields[0].SummaryText);
        Assert.Equal(new ICalendarSourceProperty("LOCATION", ";LANGUAGE=de", "Gebäude A\\, Raum 3\\nEtage 2"), fields[0].Location);
        Assert.Equal("Gebäude A, Raum 3\nEtage 2", fields[0].LocationText);
        Assert.Equal(ICalendarDateTimeKind.Zoned, fields[0].Start!.Value.Kind);
        Assert.Equal("Example/Zone", fields[0].Start!.Value.TimeZoneId);
        Assert.Equal(new DateTime(2026, 3, 3, 10, 0, 0), fields[0].End!.Value.Value);
        Assert.Null(fields[0].RecurrenceId);
        Assert.Contains(fields[0].Source.Properties, p => p.Name == "RRULE" && p.Value == "FREQ=WEEKLY;COUNT=4");
        Assert.Null(fields[1].Start);
        Assert.Null(fields[1].End);
        Assert.Null(fields[1].SummaryText);
        Assert.Null(fields[1].LocationText);
        Assert.Equal(new DateTime(2026, 3, 10, 9, 0, 0), fields[1].RecurrenceId!.Value.Value);
        Assert.Contains(fields[1].Source.Properties, p => p.Name == "STATUS" && p.Value == "CANCELLED");
    }

    [Fact]
    public void RetainsDistinctEventsWithIdenticalStartTimes()
    {
        const string item = "DTSTAMP:20260301T120000Z\nDTSTART:20260303T090000Z\nEND:VEVENT\n";
        var resource = new CalDavResource("/calendar/events.ics",
            "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:first\n" + item +
            "BEGIN:VEVENT\nUID:second\n" + item + "END:VCALENDAR\n");

        var fields = resource.ReadEventFields();

        Assert.Equal(["first", "second"], fields.Select(item => item.Uid.Value));
        Assert.Equal(fields[0].Start, fields[1].Start);
    }

    [Theory]
    [InlineData("SUMMARY:first\nsummary:second\n")]
    [InlineData("DTSTART:20260303T090000Z\ndtstart:20260303T100000Z\n")]
    [InlineData("DTEND:20260303T090000Z\nDTEND:20260303T100000Z\n")]
    [InlineData("RECURRENCE-ID:20260303T090000Z\nRECURRENCE-ID:20260303T100000Z\n")]
    [InlineData("DTSTART;VALUE=DATE:20260230\n")]
    [InlineData("SUMMARY:bad\\x\n")]
    [InlineData("SUMMARY;VALUE=URI:https://example.test\n")]
    [InlineData("LOCATION:first\nlocation:second\n")]
    [InlineData("LOCATION:bad\\x\n")]
    [InlineData("LOCATION;VALUE=URI:https://example.test\n")]
    public void RejectsInvalidOrDuplicateProjectedFields(string properties)
    {
        var resource = new CalDavResource("/calendar/event.ics",
            "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            properties + "END:VEVENT\nEND:VCALENDAR\n");

        Assert.Throws<InvalidDataException>(() => resource.ReadEventFields());
    }

    [Fact]
    public void InvalidLaterEventFailsTheWholeProjection()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\nEND:VEVENT\n" +
            "BEGIN:VEVENT\nUID:b\nDTSTAMP:20260301T120000Z\nDTSTART:invalid\nEND:VEVENT\nEND:VCALENDAR\n";

        Assert.Throws<InvalidDataException>(() => new CalDavResource("/calendar/events.ics", data).ReadEventFields());
    }

    [Fact]
    public void RejectsInvalidIdentityInManuallyConstructedSource()
    {
        var source = new ICalendarEventSource([
            new("UID", null, "a"),
            new("DTSTAMP", null, "not-a-timestamp")
        ]);

        Assert.Throws<InvalidDataException>(() => ICalendarEventFields.Read(source));
    }
}
