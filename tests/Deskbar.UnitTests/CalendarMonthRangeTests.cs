using Deskbar.Services;
using Xunit;

namespace Deskbar.UnitTests;

public sealed class CalendarMonthRangeTests
{
    [Fact]
    public void MonthBoundsFollowDaylightSavingAndPadServerQuery()
    {
        var zone = CreateZone(
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));

        var range = CalendarMonthRange.Create(new DateOnly(2026, 3, 28), zone);

        Assert.Equal(Utc(2026, 2, 28, 23, 0), range.VisibleStartUtc);
        Assert.Equal(Utc(2026, 3, 31, 22, 0), range.VisibleEndUtc);
        Assert.Equal(Utc(2026, 2, 26, 23, 0), range.QueryStartUtc);
        Assert.Equal(Utc(2026, 4, 2, 22, 0), range.QueryEndUtc);
    }

    [Fact]
    public void LeapMonthUsesFractionalHourTimeZoneOffset()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("fixed", TimeSpan.FromMinutes(345), "fixed", "fixed");

        var range = CalendarMonthRange.Create(new DateOnly(2024, 2, 29), zone);

        Assert.Equal(Utc(2024, 1, 31, 18, 15), range.VisibleStartUtc);
        Assert.Equal(Utc(2024, 2, 29, 18, 15), range.VisibleEndUtc);
        Assert.Equal(TimeSpan.FromDays(29), range.VisibleEndUtc - range.VisibleStartUtc);
    }

    [Fact]
    public void PaddingIncludesDateOnlyEventsInterpretedInDifferentServerTimeZones()
    {
        var west = TimeZoneInfo.CreateCustomTimeZone("west", TimeSpan.FromHours(-12), "west", "west");
        var east = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(14), "east", "east");
        var westRange = CalendarMonthRange.Create(new DateOnly(2026, 3, 1), west);
        var eastRange = CalendarMonthRange.Create(new DateOnly(2026, 3, 1), east);

        var marchFirstAtEasternServer = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.FromHours(14)).ToUniversalTime();
        var aprilFirstAtWesternServer = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.FromHours(-12)).ToUniversalTime();
        Assert.True(westRange.QueryStartUtc < marchFirstAtEasternServer);
        Assert.True(eastRange.QueryEndUtc > aprilFirstAtWesternServer);
    }

    [Fact]
    public void AmbiguousMidnightUsesFirstOccurrence()
    {
        var zone = CreateZone(
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1));

        var range = CalendarMonthRange.Create(new DateOnly(2026, 11, 15), zone);

        Assert.Equal(Utc(2026, 10, 31, 22, 0), range.VisibleStartUtc);
    }

    [Fact]
    public void SkippedMidnightIsReportedInsteadOfGuessing()
    {
        var zone = CreateZone(
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0), 11, 1));

        Assert.Throws<InvalidOperationException>(() => CalendarMonthRange.Create(new DateOnly(2026, 3, 1), zone));
        Assert.Throws<InvalidOperationException>(() => CalendarMonthRange.Create(new DateOnly(2026, 2, 1), zone));
    }

    [Fact]
    public void UnrepresentablePaddedBoundsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CalendarMonthRange.Create(DateOnly.MinValue, TimeZoneInfo.Utc));
        Assert.Throws<ArgumentOutOfRangeException>(() => CalendarMonthRange.Create(DateOnly.MaxValue, TimeZoneInfo.Utc));
    }

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static TimeZoneInfo CreateZone(TimeZoneInfo.TransitionTime start, TimeZoneInfo.TransitionTime end)
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1), start, end);
        return TimeZoneInfo.CreateCustomTimeZone("test-zone", TimeSpan.FromHours(1), "test", "standard", "daylight", [rule]);
    }
}
