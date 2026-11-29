namespace MyTodoApp.Application.TaskLists.GetTaskLists;

/// <summary>Response of <c>GET /api/v1/task-lists</c> (SPEC 4.2 <c>TaskListCollectionDto</c>): <c>{ "items": [...] }</c>.</summary>
public sealed record TaskListCollectionDto(IReadOnlyList<TaskListDto> Items);
