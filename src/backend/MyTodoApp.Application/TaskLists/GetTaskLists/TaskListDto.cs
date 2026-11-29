namespace MyTodoApp.Application.TaskLists.GetTaskLists;

/// <summary>
/// A list as returned by the task-list endpoints (SPEC 4.2 <c>TaskListDto</c>). <see cref="OpenTaskCount"/> counts the
/// list's tasks with <c>isCompleted = false</c>. Build it with <see cref="TaskListMappings"/>.
/// </summary>
public sealed record TaskListDto(
    Guid Id,
    string Name,
    bool IsDefault,
    int OpenTaskCount,
    DateTime CreatedAt,
    DateTime UpdatedAt);
