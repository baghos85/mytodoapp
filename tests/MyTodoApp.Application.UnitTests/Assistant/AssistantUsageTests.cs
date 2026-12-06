using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Domain.UnitTests.Assistant;

public sealed class AssistantUsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Start_UserAndTime_IsAnEmptyRowForThatMonth()
    {
        var userId = Guid.CreateVersion7();

        var usage = AssistantUsage.Start(userId, Now);

        Assert.Equal(userId, usage.UserId);
        Assert.Equal(new DateOnly(2026, 12, 1), usage.Month);
        Assert.Equal(0, usage.CostNanoUsd);
    }

    [Fact]
    public void StartApp_Time_IsAnEmptyRowForThatMonth()
    {
        var usage = AssistantAppUsage.Start(Now);

        Assert.Equal(new DateOnly(2026, 12, 1), usage.Month);
        Assert.Equal(0, usage.CostNanoUsd);
    }
}
