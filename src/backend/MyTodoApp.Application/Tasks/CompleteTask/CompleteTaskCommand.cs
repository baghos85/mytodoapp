namespace MyTodoApp.Application.Tasks.CompleteTask;

/// <summary>Endpoint 15, <c>POST /api/v1/tasks/{taskId}/complete</c>: mark one of the signed-in user's tasks done.</summary>
public sealed record CompleteTaskCommand(Guid TaskId);
