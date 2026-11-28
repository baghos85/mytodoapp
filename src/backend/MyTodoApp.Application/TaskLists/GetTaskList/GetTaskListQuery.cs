namespace MyTodoApp.Application.TaskLists.GetTaskList;

/// <summary>Endpoint 6, <c>GET /api/v1/task-lists/{listId}</c>: one list of the signed-in user.</summary>
public sealed record GetTaskListQuery(Guid ListId);
