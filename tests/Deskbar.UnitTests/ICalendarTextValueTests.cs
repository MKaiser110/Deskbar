using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarTextValueTests
{
    [Theory]
    [InlineData("UID", null, "id\\,one\\;two\\\\three", "id,one;two\\three")]
    [InlineData("SUMMARY", ";VALUE=\"text\";LANGUAGE=de", "Hallo\\nWelt\\NEnde", "Hallo\nWelt\nEnde")]
    [InlineData("SUMMARY", ";ALTREP=\"https://example.test/a;b\";X-A=\"x;y\",\"z\";VALUE=TEXT", "a:b ^n", "a:b ^n")]
    [InlineData("SUMMARY", null, "", "")]
    [InlineData("SUMMARY", null, "ä\tz", "ä\tz")]
    public void DecodesTextWithoutChangingSource(string name, string? parameters, string value, string expected)
    {
        var source = new ICalendarSourceProperty(name, parameters, value);

        Assert.Equal(expected, ICalendarTextValue.Parse(source));
        Assert.Equal(value, source.Value);
    }

    [Theory]
    [InlineData("SUMMARY", null, "bad\\")]
    [InlineData("SUMMARY", null, "bad\\x")]
    [InlineData("SUMMARY", null, "bad\\:")]
    [InlineData("SUMMARY", null, "bad,comma")]
    [InlineData("SUMMARY", null, "bad;semicolon")]
    [InlineData("SUMMARY", null, "bad\nline")]
    [InlineData("SUMMARY", null, "bad\u0001control")]
    [InlineData("SUMMARY", ";VALUE=URI", "https://example.test")]
    [InlineData("SUMMARY", ";VALUE=TEXT;value=TEXT", "text")]
    [InlineData("SUMMARY", ";VALUE=TEXT,TEXT", "text")]
    [InlineData("SUMMARY", ";VALUE=\"unfinished", "text")]
    [InlineData("DESCRIPTION", null, "text")]
    public void RejectsUnsupportedOrMalformedText(string name, string? parameters, string value)
    {
        Assert.Throws<InvalidDataException>(() =>
            ICalendarTextValue.Parse(new ICalendarSourceProperty(name, parameters, value)));
    }

    [Fact]
    public void EmptyDecodedUidIsNotAValidIdentity()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:\\n\nDTSTAMP:20260301T120000Z\nEND:VEVENT\nEND:VCALENDAR\n";
        var resource = new CalDavResource("/calendar/event.ics", data);

        Assert.Throws<InvalidDataException>(() => resource.ReadEventFields());
    }

    [Fact]
    public void ReadsUnfoldedSummaryFromResource()
    {
        const string data = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:id\r\nDTSTAMP:20260301T120000Z\r\n" +
            "SUMMARY:Line\\nFolded\r\n value\\, more\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var fields = Assert.Single(new CalDavResource("/calendar/event.ics", data).ReadEventFields());

        Assert.Equal("Line\nFoldedvalue, more", fields.SummaryText);
        Assert.Equal("Line\\nFoldedvalue\\, more", fields.Summary!.Value);
    }

    [Fact]
    public void InvalidTextInLaterEventFailsTheWholeProjection()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260301T120000Z\nEND:VEVENT\n" +
            "BEGIN:VEVENT\nUID:b\nDTSTAMP:20260301T120000Z\nSUMMARY:bad\\x\nEND:VEVENT\nEND:VCALENDAR\n";

        Assert.Throws<InvalidDataException>(() => new CalDavResource("/calendar/events.ics", data).ReadEventFields());
    }
}
