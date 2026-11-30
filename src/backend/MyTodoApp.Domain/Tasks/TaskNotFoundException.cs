using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.Tasks;

/// <summary>
/// The task does not exist <b>or belongs to another user</b>: both give the same <c>404</c> (never leak existence).
/// </summary>
public sealed class TaskNotFoundException(Exception? innerException = null)
    : NotFoundException(DefaultMessage, innerException)
{
    public const string DefaultMessage = "Task not found.";
}
