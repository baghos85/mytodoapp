using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.GetTask;

/// <summary>
/// A task as returned by the task endpoints (SPEC 4.2 <c>TaskDto</c>). <see cref="ListName"/> is the owning list's
/// name (for the smart views). Build it with <see cref="TaskMappings"/>.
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
    DateTime UpdatedAt);
