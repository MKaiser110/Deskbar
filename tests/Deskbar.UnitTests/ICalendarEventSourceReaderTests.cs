using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarEventSourceReaderTests
{
    [Fact]
    public void PreservesOriginalEventPropertiesParametersAndFoldedValues()
    {
        const string data = "BEGIN:VCALENDAR\r\nBEGIN:VTIMEZONE\r\nTZID:Example/Zone\r\nEND:VTIMEZONE\r\n" +
            "BEGIN:VEVENT\r\nUID;X-SOURCE=\"https://example.test/a\":event\\,123\r\n" +
            "DTSTAMP:20260301T120000Z\r\nDTSTART;TZID=Example/Zone:20260303T090000\r\n" +
            "SUMMARY;LANGUAGE=de:Termin\\, mit\r\n Fortsetzung\r\nRRULE:FREQ=WEEKLY;COUNT=4\r\n" +
            "EXDATE;TZID=Example/Zone:20260310T090000\r\n" +
            "EXDATE;TZID=Example/Zone:20260324T090000\r\n" +
            "BEGIN:VALARM\r\nUID:alarm\r\nSUMMARY:ignored\r\nEND:VALARM\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:event\\,123\r\nDTSTAMP:20260301T130000Z\r\n" +
            "RECURRENCE-ID;TZID=Example/Zone:20260317T090000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var events = ICalendarEventSourceReader.Read(data);

        Assert.Equal(2, events.Count);
        Assert.Collection(events[0].Properties,
            property => Assert.Equal(new ICalendarSourceProperty("UID", ";X-SOURCE=\"https://example.test/a\"", "event\\,123"), property),
            property => Assert.Equal(new ICalendarSourceProperty("DTSTAMP", null, "20260301T120000Z"), property),
            property => Assert.Equal(new ICalendarSourceProperty("DTSTART", ";TZID=Example/Zone", "20260303T090000"), property),
            property => Assert.Equal(new ICalendarSourceProperty("SUMMARY", ";LANGUAGE=de", "Termin\\, mitFortsetzung"), property),
            property => Assert.Equal(new ICalendarSourceProperty("RRULE", null, "FREQ=WEEKLY;COUNT=4"), property),
            property => Assert.Equal(new ICalendarSourceProperty("EXDATE", ";TZID=Example/Zone", "20260310T090000"), property),
            property => Assert.Equal(new ICalendarSourceProperty("EXDATE", ";TZID=Example/Zone", "20260324T090000"), property));
        Assert.Equal("RECURRENCE-ID", events[1].Properties[2].Name);
        Assert.Equal(";TZID=Example/Zone", events[1].Properties[2].Parameters);
    }

    [Fact]
    public void ReturnsNoEventsForCalendarWithoutEventComponents()
    {
        Assert.Empty(ICalendarEventSourceReader.Read("BEGIN:VCALENDAR\nEND:VCALENDAR\n"));
    }

    [Fact]
    public void RejectsMalformedLaterEventInsteadOfReturningPartialSources()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\nEND:VEVENT\n" +
            "BEGIN:VEVENT\nDTSTAMP:20260301T120000Z\nEND:VEVENT\nEND:VCALENDAR\n";
        Assert.Throws<InvalidDataException>(() => ICalendarEventSourceReader.Read(data));
    }

    [Theory]
    [InlineData(100_000, true)]
    [InlineData(100_001, false)]
    public void EnforcesEventPropertyLimit(int count, bool allowed)
    {
        var data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\n" +
            string.Concat(Enumerable.Repeat("X-A:a\n", count - 2)) + "END:VEVENT\nEND:VCALENDAR\n";
        if (allowed)
        {
            Assert.Equal(count, Assert.Single(ICalendarEventSourceReader.Read(data)).Properties.Count);
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => ICalendarEventSourceReader.Read(data));
        }
    }

    [Theory]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void EnforcesEventLimit(int count, bool allowed)
    {
        const string item = "BEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\nEND:VEVENT\n";
        var data = "BEGIN:VCALENDAR\n" + string.Concat(Enumerable.Repeat(item, count)) + "END:VCALENDAR\n";
        if (allowed)
        {
            Assert.Equal(count, ICalendarEventSourceReader.Read(data).Count);
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => ICalendarEventSourceReader.Read(data));
        }
    }
}
