namespace MyTodoApp.Domain.Common;

/// <summary>
/// The request conflicts with the current state (duplicate name, limit reached, protected resource). Maps to <c>409</c>.
/// Not sealed: features may derive specific exceptions. An inner exception is the technical cause; it is logged, never
/// returned to the client.
/// </summary>
public class ConflictException(string message, Exception? innerException = null)
    : DomainException(message, innerException);
