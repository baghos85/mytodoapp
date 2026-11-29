namespace MyTodoApp.Application.TaskLists.RenameTaskList;

/// <summary>Endpoint 8, <c>PUT /api/v1/task-lists/{listId}</c>: rename one of the signed-in user's lists.</summary>
public sealed record RenameTaskListCommand(Guid ListId, string Name);
