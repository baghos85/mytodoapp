using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.TaskLists;

/// <summary>
/// The list does not exist <b>or belongs to another user</b>: both give the same <c>404</c> (never leak existence).
/// </summary>
public sealed class TaskListNotFoundException() : NotFoundException(DefaultMessage)
{
    public const string DefaultMessage = "The list was not found.";
}
