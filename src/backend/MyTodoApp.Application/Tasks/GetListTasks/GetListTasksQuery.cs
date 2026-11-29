namespace MyTodoApp.Application.Tasks.GetListTasks;

/// <summary>
/// Endpoint 10, <c>GET /api/v1/task-lists/{listId}/tasks?status=open|completed|all</c>: the tasks of one of the
/// signed-in user's lists. <see cref="Status"/> is the raw query value; <c>null</c> means <c>open</c>.
/// </summary>
public sealed record GetListTasksQuery(Guid ListId, string? Status);
