using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class DeleteSummaryTests
{
    [Fact]
    public void For_TaskWithDueDate_NamesTitleListAndDate()
    {
        var summary = DeleteSummary.For(Task(new DateOnly(2026, 12, 4)));

        Assert.Equal("Delete \"Buy milk\" (Groceries, due 2026-12-04)?", summary);
    }

    [Fact]
    public void For_TaskWithoutDueDate_NamesTitleAndList()
    {
        var summary = DeleteSummary.For(Task(dueDate: null));

        Assert.Equal("Delete \"Buy milk\" (Groceries)?", summary);
    }

    private static TaskDto Task(DateOnly? dueDate) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        "Groceries",
        "Buy milk",
        "Oat milk",
        dueDate,
        TaskPriority.Medium,
        IsCompleted: false,
        CompletedAt: null,
        CreatedAt: DateTime.UtcNow,
        UpdatedAt: DateTime.UtcNow);
}
