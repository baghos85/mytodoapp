using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.UnitTests.Assistant;

public sealed class AssistantLimitReachedExceptionTests
{
    private static readonly DateOnly December = new(2026, 12, 1);

    [Fact]
    public void Create_UserLimit_HasTheUserTextWithTheResetDate()
    {
        var exception = new AssistantLimitReachedException(AssistantLimit.User, December);

        Assert.IsAssignableFrom<DomainException>(exception);
        Assert.Equal(AssistantLimit.User, exception.Limit);
        Assert.Equal(
            "You have used your assistant allowance for this month. It resets on 1 January 2027 (UTC).",
            exception.Message);
    }

    [Fact]
    public void Create_AppLimit_HasTheAppTextWithTheResetDate()
    {
        var exception = new AssistantLimitReachedException(AssistantLimit.App, December);

        Assert.Equal(AssistantLimit.App, exception.Limit);
        Assert.Equal(
            "The assistant has reached this month's limit for all users. It resets on 1 January 2027 (UTC).",
            exception.Message);
    }

    [Fact]
    public void Create_December_ResetsAtTheStartOfJanuaryUtc()
    {
        var exception = new AssistantLimitReachedException(AssistantLimit.User, December);

        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), exception.ResetsAt);
    }

    [Fact]
    public void Create_UnknownLimit_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AssistantLimitReachedException((AssistantLimit)99, December));
    }
}
