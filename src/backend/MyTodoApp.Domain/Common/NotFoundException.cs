namespace MyTodoApp.Domain.Common;

/// <summary>
/// The resource does not exist <b>or is owned by another user</b> (never leak existence). Maps to <c>404</c>.
/// Not sealed: features may derive specific exceptions (e.g. <c>TaskNotFoundException</c>). An inner exception is the
/// technical cause; it is logged, never returned to the client.
/// </summary>
public class NotFoundException(string message, Exception? innerException = null)
    : DomainException(message, innerException);
