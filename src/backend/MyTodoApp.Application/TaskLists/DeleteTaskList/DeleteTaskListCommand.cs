namespace MyTodoApp.Application.TaskLists.DeleteTaskList;

/// <summary>Endpoint 9, <c>DELETE /api/v1/task-lists/{listId}</c>: delete one of the signed-in user's lists and its tasks.</summary>
public sealed record DeleteTaskListCommand(Guid ListId);
