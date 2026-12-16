using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.Common;

/// <summary>Hand-written mapping from <see cref="TodoTask"/> to <see cref="TaskDto"/> (no AutoMapper).</summary>
public static class TaskMappings
{
    /// <summary>
    /// Projects tasks straight to DTOs in SQL; <c>listName</c> comes from an inner join on <paramref name="lists"/>
    /// (every task has a list, ADR-012). Keeps the order of <paramref name="tasks"/>: EF Core keeps the outer query's
    /// ordering through the join, also after <c>Take</c>. The caller filters <paramref name="tasks"/> by the current user.
    /// </summary>
    public static IQueryable<TaskDto> SelectDto(this IQueryable<TodoTask> tasks, IQueryable<TaskList> lists) =>
        tasks.Join(lists, task => task.ListId, list => list.Id, (task, list) => new TaskDto(
            task.Id,
            task.ListId,
            list.Name,
            task.Title,
            task.Notes,
            task.DueDate,
            task.Priority,
            task.IsCompleted,
            task.CompletedAt,
            task.CreatedAt,
            task.UpdatedAt,
            task.DueTime,
            task.DurationMinutes));

    /// <summary>Maps a task whose list name is already known (e.g. right after creating it).</summary>
    public static TaskDto ToDto(this TodoTask task, string listName) =>
        new(
            task.Id,
            task.ListId,
            listName,
            task.Title,
            task.Notes,
            task.DueDate,
            task.Priority,
            task.IsCompleted,
            task.CompletedAt,
            task.CreatedAt,
            task.UpdatedAt,
            task.DueTime,
            task.DurationMinutes);
}
