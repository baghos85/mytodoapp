using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.UpdateTask;

/// <summary>
/// Endpoint 13, <c>PUT /api/v1/tasks/{taskId}</c>: replace the editable fields of one of the signed-in user's tasks
/// and move it to <see cref="ListId"/> if that differs. <c>null</c> notes / due date clear them. The completion state
/// is not changed.
/// </summary>
public sealed record UpdateTaskCommand(
    Guid TaskId,
    string Title,
    string? Notes,
    DateOnly? DueDate,
    TaskPriority Priority,
    Guid ListId);
