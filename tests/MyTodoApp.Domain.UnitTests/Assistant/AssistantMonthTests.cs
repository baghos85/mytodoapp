using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Domain.UnitTests.Assistant;

public sealed class AssistantMonthTests
{
    [Fact]
    public void Of_MiddleOfTheMonth_ReturnsTheFirstDay()
    {
        var month = AssistantMonth.Of(new DateTimeOffset(2026, 12, 6, 14, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 12, 1), month);
    }

    [Fact]
    public void Of_LocalNewYearsEveButAlreadyJanuaryInUtc_ReturnsJanuary()
    {
        // 23:30 in New York on 31 December is 04:30 UTC on 1 January.
        var month = AssistantMonth.Of(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.FromHours(-5)));

        Assert.Equal(new DateOnly(2027, 1, 1), month);
    }

    [Fact]
    public void Of_LastTickOfTheMonthInUtc_ReturnsThatMonth()
    {
        var lastTick = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(-1);

        Assert.Equal(new DateOnly(2026, 12, 1), AssistantMonth.Of(lastTick));
    }

    [Theory]
    [InlineData(2026, 12, 2027, 1)]
    [InlineData(2027, 1, 2027, 2)]
    public void NextReset_Month_ReturnsTheFirstDayOfTheNextMonth(int year, int month, int resetYear, int resetMonth)
    {
        var reset = AssistantMonth.NextReset(new DateOnly(year, month, 1));

        Assert.Equal(new DateOnly(resetYear, resetMonth, 1), reset);
    }
}
