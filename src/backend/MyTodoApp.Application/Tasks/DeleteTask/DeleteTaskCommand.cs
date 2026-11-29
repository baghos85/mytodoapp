namespace MyTodoApp.Application.Tasks.DeleteTask;

/// <summary>Endpoint 14, <c>DELETE /api/v1/tasks/{taskId}</c>: permanently delete one of the signed-in user's tasks.</summary>
public sealed record DeleteTaskCommand(Guid TaskId);
