using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Domain.UnitTests.Assistant;

public sealed class AssistantAppUsageTests
{
    [Fact]
    public void Start_Time_IsAnEmptyRowForThatMonth()
    {
        var usage = AssistantAppUsage.Start(new DateTimeOffset(2026, 12, 6, 14, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 12, 1), usage.Month);
        Assert.Equal(0, usage.CostNanoUsd);
    }
}
