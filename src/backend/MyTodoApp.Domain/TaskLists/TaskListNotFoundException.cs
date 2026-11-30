using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.TaskLists;

/// <summary>
/// The list does not exist <b>or belongs to another user</b>: both give the same <c>404</c> (never leak existence).
/// </summary>
public sealed class TaskListNotFoundException(Exception? innerException = null)
    : NotFoundException(DefaultMessage, innerException)
{
    public const string DefaultMessage = "List not found.";
}
