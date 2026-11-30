namespace MyTodoApp.Application.TaskLists.Common;

/// <summary>Response of <c>GET /api/v1/task-lists</c> (SPEC 4.2 <c>TaskListCollectionDto</c>): <c>{ "items": [...] }</c>.</summary>
public sealed record TaskListCollectionDto(IReadOnlyList<TaskListDto> Items);
