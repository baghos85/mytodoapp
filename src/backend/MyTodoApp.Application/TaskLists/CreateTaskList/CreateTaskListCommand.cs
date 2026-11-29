namespace MyTodoApp.Application.TaskLists.CreateTaskList;

/// <summary>Endpoint 7, <c>POST /api/v1/task-lists</c>: create a list for the signed-in user (name is trimmed).</summary>
public sealed record CreateTaskListCommand(string Name);
