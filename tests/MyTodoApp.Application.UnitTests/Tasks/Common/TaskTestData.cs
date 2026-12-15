using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.Common;

/// <summary>Arrange / assert helpers for the task handler tests; each uses its own context.</summary>
internal static class TaskTestData
{
    /// <summary>Adds a task created at the database's current time, completed at that time if <paramref name="completed"/>.</summary>
    public static async Task<TodoTask> AddTaskAsync(
        this SqliteTestDatabase database,
        Guid userId,
        Guid listId,
        CancellationToken ct,
        string title = "Task",
        string? notes = null,
        DateOnly? dueDate = null,
        TaskPriority priority = TaskPriority.Medium,
        bool completed = false,
        TimeOnly? dueTime = null,
        int? durationMinutes = null)
    {
        var now = database.Time.GetUtcNow();
        var task = TodoTask.Create(userId, listId, title, notes, dueDate, priority, now, dueTime, durationMinutes);
        if (completed)
        {
            task.Complete(now);
        }

        await using var context = database.CreateContext();
        context.Tasks.Add(task);
        await context.SaveChangesAsync(ct);
        return task;
    }

    /// <summary>Adds <paramref name="count"/> tasks (all due <paramref name="dueDate"/>) in one save (for the 500-item cap).</summary>
    public static async Task AddManyTasksAsync(
        this SqliteTestDatabase database,
        Guid userId,
        Guid listId,
        int count,
        bool completed,
        CancellationToken ct,
        DateOnly? dueDate = null)
    {
        var now = database.Time.GetUtcNow();
        await using var context = database.CreateContext();
        for (var i = 0; i < count; i++)
        {
            var task = TodoTask.Create(userId, listId, $"Task {i}", null, dueDate, TaskPriority.Medium, now);
            if (completed)
            {
                task.Complete(now);
            }

            context.Tasks.Add(task);
        }

        await context.SaveChangesAsync(ct);
    }

    /// <summary>The stored task, or <c>null</c> if it doesn't exist (read with a fresh context).</summary>
    public static async Task<TodoTask?> FindTaskAsync(this SqliteTestDatabase database, Guid taskId, CancellationToken ct)
    {
        await using var context = database.CreateContext();
        return await context.Tasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId, ct);
    }
}
