using MyTodoApp.Application.Common.Time;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.UnitTests.Common.Time;

public sealed class UserTimeZoneTests
{
    [Theory]
    [InlineData("Europe/Paris")]
    [InlineData("UTC")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Kolkata")]
    public void TryResolve_KnownIanaId_ReturnsTrueAndTheZone(string timeZoneId)
    {
        var resolved = UserTimeZone.TryResolve(timeZoneId, out var timeZone);

        Assert.True(resolved);
        Assert.NotNull(timeZone);
        Assert.Equal(
            TimeZoneInfo.FindSystemTimeZoneById(timeZoneId).GetUtcOffset(DateTimeOffset.UnixEpoch),
            timeZone.GetUtcOffset(DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Europe/Pari")]
    [InlineData("../../etc/passwd")]
    [InlineData("Europe/Paris\0")]
    public void TryResolve_MissingOrUnknownId_ReturnsFalse(string? timeZoneId)
    {
        var resolved = UserTimeZone.TryResolve(timeZoneId, out var timeZone);

        Assert.False(resolved);
        Assert.Null(timeZone);
    }

    [Fact]
    public void Resolve_KnownId_ReturnsTheZone()
    {
        var timeZone = UserTimeZone.Resolve("Europe/Paris");

        Assert.Equal(TimeSpan.FromHours(1), timeZone.GetUtcOffset(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Not/AZone")]
    public void Resolve_MissingOrUnknownId_ThrowsValidationForTimeZone(string? timeZoneId)
    {
        var exception = Assert.Throws<DomainValidationException>(() => UserTimeZone.Resolve(timeZoneId));

        Assert.Equal("timeZone", exception.Field);
        Assert.Equal("The time zone is missing or unknown.", exception.Message);
    }
}
