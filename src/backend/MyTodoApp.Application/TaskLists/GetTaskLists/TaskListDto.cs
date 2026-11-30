namespace MyTodoApp.Application.TaskLists.GetTaskLists;

/// <summary>
/// A list as returned by the task-list endpoints (SPEC 4.2 <c>TaskListDto</c>). <see cref="OpenTaskCount"/> counts the
/// list's tasks with <c>isCompleted = false</c>, <see cref="CompletedTaskCount"/> those with <c>isCompleted = true</c>
/// (ADR-027). Build it with <see cref="TaskListMappings"/>.
/// </summary>
public sealed record TaskListDto(
    Guid Id,
    string Name,
    bool IsDefault,
    int OpenTaskCount,
    int CompletedTaskCount,
    DateTime CreatedAt,
    DateTime UpdatedAt);
