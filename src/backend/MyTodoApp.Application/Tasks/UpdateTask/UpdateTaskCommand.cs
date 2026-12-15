using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.UpdateTask;

/// <summary>
/// Endpoint 13, <c>PUT /api/v1/tasks/{taskId}</c>: replace the editable fields of one of the signed-in user's tasks
/// and move it to <see cref="ListId"/> if that differs. <c>null</c> notes / due date clear them. The completion state
/// is not changed.
/// <para>
/// <see cref="DueTime"/> and <see cref="DurationMinutes"/> default to <see cref="Optional{T}.Missing"/>: keep the stored
/// value, except that a clear cascades (no due date clears a missing time, no time clears a missing duration; SPEC 4.6
/// (13)). <c>Optional&lt;TimeOnly?&gt;.Of(null)</c> clears explicitly. Callers that don't know about times (e.g. the assistant's
/// <c>update_task</c> until the owner's issue) keep them this way.
/// </para>
/// </summary>
public sealed record UpdateTaskCommand(
    Guid TaskId,
    string Title,
    string? Notes,
    DateOnly? DueDate,
    TaskPriority Priority,
    Guid ListId,
    Optional<TimeOnly?> DueTime = default,
    Optional<int?> DurationMinutes = default);
