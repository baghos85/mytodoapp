namespace MyTodoApp.Application.Tasks.UncompleteTask;

/// <summary>Endpoint 16, <c>POST /api/v1/tasks/{taskId}/uncomplete</c>: mark one of the signed-in user's tasks not done.</summary>
public sealed record UncompleteTaskCommand(Guid TaskId);
