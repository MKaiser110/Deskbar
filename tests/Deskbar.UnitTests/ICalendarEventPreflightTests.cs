using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class ICalendarEventPreflightTests
{
    [Fact]
    public void AcceptsFoldedPropertiesQuotedParametersAndNestedAlarm()
    {
        const string data = "begin:vcalendar\r\nbegin:vevent\r\n" +
            "UID;X-SOURCE=\"https://example.test/a\":event-\r\n 123\r\n" +
            "dtstamp;X-TEST=ok:20260228T120000Z\r\nBEGIN:VALARM\r\nUID:alarm\r\nEND:VALARM\r\n" +
            "end:vevent\r\nEND:VCALENDAR\r\n";

        ICalendarEventPreflight.Validate(data);
    }

    [Fact]
    public void ChecksEveryEventIncludingOverrides()
    {
        const string data = "BEGIN:VCALENDAR\nBEGIN:VEVENT\nUID:a\nDTSTAMP:20260228T120000Z\n" +
            "END:VEVENT\nBEGIN:VEVENT\nUID:a\nRECURRENCE-ID:20260301T120000Z\n" +
            "DTSTAMP:20260228T130000Z\nEND:VEVENT\nEND:VCALENDAR";

        ICalendarEventPreflight.Validate(data);
        Assert.Throws<InvalidDataException>(() =>
            ICalendarEventPreflight.Validate(data.Replace("DTSTAMP:20260228T130000Z\n", "", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("DTSTAMP:20260228T120000Z")]
    [InlineData("UID:a")]
    [InlineData("UID:\nDTSTAMP:20260228T120000Z")]
    [InlineData("UID:a\nUID:b\nDTSTAMP:20260228T120000Z")]
    [InlineData("UID:a\nDTSTAMP:20260228T120000Z\nDTSTAMP:20260228T120000Z")]
    [InlineData("UID:a\nDTSTAMP:20260230T120000Z")]
    [InlineData("UID:a\nDTSTAMP:20260228T120000")]
    [InlineData("BEGIN:VALARM\nUID:a\nDTSTAMP:20260228T120000Z\nEND:VALARM")]
    public void RejectsMissingDuplicateOrInvalidEventIdentity(string properties)
    {
        var data = $"BEGIN:VCALENDAR\nBEGIN:VEVENT\n{properties}\nEND:VEVENT\nEND:VCALENDAR\n";
        Assert.Throws<InvalidDataException>(() => ICalendarEventPreflight.Validate(data));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" UID:a\n")]
    [InlineData("BEGIN:VCALENDAR\rEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\n\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nSUMMARY;X=\"unterminated:value\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nUID;X:value\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nUID;X=\"value\"invalid:a\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nBEGIN:VEVENT\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nBEGIN:VALARM\nBEGIN:VEVENT\nEND:VEVENT\nEND:VALARM\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nEND:VCALENDAR\nBEGIN:VCALENDAR\nEND:VCALENDAR")]
    [InlineData("BEGIN:VCALENDAR\nEND:VCALENDAR\nSUMMARY:outside")]
    public void RejectsMalformedLineOrComponentStructure(string data)
    {
        Assert.Throws<InvalidDataException>(() => ICalendarEventPreflight.Validate(data));
    }

    [Fact]
    public void RejectsExcessiveDataAndComponentDepth()
    {
        Assert.Throws<InvalidDataException>(() => ICalendarEventPreflight.Validate(new string('x', 8 * 1024 * 1024 + 1)));
        var data = "BEGIN:VCALENDAR\n" + string.Concat(Enumerable.Repeat("BEGIN:X\n", 64));
        Assert.Throws<InvalidDataException>(() => ICalendarEventPreflight.Validate(data));
    }
}
