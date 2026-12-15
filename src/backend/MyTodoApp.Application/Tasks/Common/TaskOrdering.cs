using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.Common;

/// <summary>Deterministic task sort orders (SPEC 5.4); the final tie-breaker is always <c>id</c> ascending.</summary>
public static class TaskOrdering
{
    /// <summary>
    /// Open tasks: <c>dueDate</c> ascending with no due date last, then within a day timed tasks first by
    /// <c>dueTime</c> ascending (ADR-037), then <c>priority</c> descending (High first), then <c>createdAt</c> ascending,
    /// then <c>id</c>.
    /// </summary>
    public static IOrderedQueryable<TodoTask> OrderOpen(this IQueryable<TodoTask> tasks) =>
        tasks
            .OrderBy(task => task.DueDate == null)
            .ThenBy(task => task.DueDate)
            .ThenBy(task => task.DueTime == null)
            .ThenBy(task => task.DueTime)
            .ThenByDescending(task => task.Priority)
            .ThenBy(task => task.CreatedAt)
            .ThenBy(task => task.Id);

    /// <summary>Completed tasks: <c>completedAt</c> descending (most recent first), then <c>id</c>.</summary>
    public static IOrderedQueryable<TodoTask> OrderCompleted(this IQueryable<TodoTask> tasks) =>
        tasks
            .OrderByDescending(task => task.CompletedAt)
            .ThenBy(task => task.Id);
}
