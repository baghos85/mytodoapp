namespace MyTodoApp.Application.Tasks.GetTask;

/// <summary>Endpoint 12, <c>GET /api/v1/tasks/{taskId}</c>: one task of the signed-in user.</summary>
public sealed record GetTaskQuery(Guid TaskId);
