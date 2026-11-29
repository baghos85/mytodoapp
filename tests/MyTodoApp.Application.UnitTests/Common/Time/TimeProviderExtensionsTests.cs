using System.Globalization;
using MyTodoApp.Application.Common.Time;

namespace MyTodoApp.Application.UnitTests.Common.Time;

public sealed class TimeProviderExtensionsTests
{
    [Theory]
    // SPEC 5.1 example: late evening UTC is already the next day in Paris.
    [InlineData("2026-03-28T23:30:00Z", "Europe/Paris", "2026-03-29")]
    [InlineData("2026-03-28T23:30:00Z", "UTC", "2026-03-28")]
    // Local midnight is the boundary (Paris is UTC+1 in winter).
    [InlineData("2026-01-15T22:59:59Z", "Europe/Paris", "2026-01-15")]
    [InlineData("2026-01-15T23:00:00Z", "Europe/Paris", "2026-01-16")]
    // Zones behind UTC are still on the previous day.
    [InlineData("2026-03-28T06:00:00Z", "America/Los_Angeles", "2026-03-27")]
    [InlineData("2026-03-28T07:00:00Z", "America/Los_Angeles", "2026-03-28")]
    // Zones far ahead of UTC (Auckland is UTC+13 in its summer).
    [InlineData("2026-01-15T10:59:59Z", "Pacific/Auckland", "2026-01-15")]
    [InlineData("2026-01-15T11:00:00Z", "Pacific/Auckland", "2026-01-16")]
    public void GetToday_InstantAndTimeZone_ReturnsLocalDate(string utcNow, string timeZoneId, string expected)
    {
        var time = new FixedTimeProvider(DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture));

        var today = time.GetToday(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));

        Assert.Equal(DateOnly.Parse(expected, CultureInfo.InvariantCulture), today);
    }

    [Theory]
    // Paris switches to summer time on 2026-03-29 at 01:00 UTC (02:00 -> 03:00 local): still UTC+1 at midnight.
    [InlineData("2026-03-28T22:59:59Z", "2026-03-28")]
    [InlineData("2026-03-28T23:00:00Z", "2026-03-29")]
    // ... and the next midnight is at 22:00 UTC (UTC+2).
    [InlineData("2026-03-29T21:59:59Z", "2026-03-29")]
    [InlineData("2026-03-29T22:00:00Z", "2026-03-30")]
    // Back to winter time on 2026-10-25 at 01:00 UTC (03:00 -> 02:00 local): midnight before is at 22:00 UTC ...
    [InlineData("2026-10-24T21:59:59Z", "2026-10-24")]
    [InlineData("2026-10-24T22:00:00Z", "2026-10-25")]
    // ... and the next one at 23:00 UTC (UTC+1).
    [InlineData("2026-10-25T22:59:59Z", "2026-10-25")]
    [InlineData("2026-10-25T23:00:00Z", "2026-10-26")]
    public void GetToday_AroundDstChangesInParis_DayChangesAtLocalMidnight(string utcNow, string expected)
    {
        var time = new FixedTimeProvider(DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture));

        var today = time.GetToday(TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"));

        Assert.Equal(DateOnly.Parse(expected, CultureInfo.InvariantCulture), today);
    }

    [Fact]
    public void GetToday_ClockAdvances_FollowsTheTimeProvider()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 3, 28, 22, 30, 0, TimeSpan.Zero));
        var paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
        var before = time.GetToday(paris);

        time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(new DateOnly(2026, 3, 28), before);
        Assert.Equal(new DateOnly(2026, 3, 29), time.GetToday(paris));
    }
}
