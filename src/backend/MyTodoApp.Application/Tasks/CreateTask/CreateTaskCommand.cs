using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.CreateTask;

/// <summary>
/// Endpoint 11, <c>POST /api/v1/task-lists/{listId}/tasks</c>: create an open task in one of the signed-in user's
/// lists. Title is trimmed; blank notes become <c>null</c>. <see cref="DueTime"/> (wall-clock, needs a due date) and
/// <see cref="DurationMinutes"/> (needs a time) are optional and come last, so callers without times need no change.
/// </summary>
public sealed record CreateTaskCommand(
    Guid ListId,
    string Title,
    string? Notes,
    DateOnly? DueDate,
    TaskPriority Priority,
    TimeOnly? DueTime = null,
    int? DurationMinutes = null);
