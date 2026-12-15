using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.Common;

/// <summary>
/// A task as returned by the task endpoints (SPEC 4.2 <c>TaskDto</c>). <see cref="ListName"/> is the owning list's
/// name (for the smart views). Build it with <see cref="TaskMappings"/>. <see cref="DueTime"/> is written as
/// <c>"HH:mm"</c> by the API's JSON setup. The two time fields come last (with defaults) so that code written before
/// them keeps compiling.
/// </summary>
public sealed record TaskDto(
    Guid Id,
    Guid ListId,
    string ListName,
    string Title,
    string? Notes,
    DateOnly? DueDate,
    TaskPriority Priority,
    bool IsCompleted,
    DateTime? CompletedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    TimeOnly? DueTime = null,
    int? DurationMinutes = null);
