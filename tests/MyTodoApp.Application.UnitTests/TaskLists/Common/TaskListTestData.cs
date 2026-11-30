using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.TaskLists.Common;

/// <summary>Arrange helpers for the task-list handler tests; each saves through its own context.</summary>
internal static class TaskListTestData
{
    public static async Task<TaskList> AddListAsync(this SqliteTestDatabase database, Guid userId, string name, CancellationToken ct)
    {
        var list = TaskList.Create(userId, name, database.Time.GetUtcNow());
        await using var context = database.CreateContext();
        context.TaskLists.Add(list);
        await context.SaveChangesAsync(ct);
        return list;
    }

    public static async Task<TaskList> GetInboxAsync(this SqliteTestDatabase database, Guid userId, CancellationToken ct)
    {
        await using var context = database.CreateContext();
        return await context.TaskLists.AsNoTracking().SingleAsync(l => l.UserId == userId && l.IsDefault, ct);
    }

    public static async Task<TodoTask> AddTaskAsync(
        this SqliteTestDatabase database, Guid userId, Guid listId, bool completed, CancellationToken ct)
    {
        var task = TodoTask.Create(userId, listId, "Task", null, null, TaskPriority.Medium, database.Time.GetUtcNow());
        if (completed)
        {
            task.Complete(database.Time.GetUtcNow());
        }

        await using var context = database.CreateContext();
        context.Tasks.Add(task);
        await context.SaveChangesAsync(ct);
        return task;
    }
}
