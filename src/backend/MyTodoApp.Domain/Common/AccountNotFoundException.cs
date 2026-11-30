namespace MyTodoApp.Domain.Common;

/// <summary>
/// The signed-in user's account no longer exists (deleted on another device while this session was still accepted).
/// Maps to <c>401</c>, so it is deliberately not a <see cref="NotFoundException"/>. The inner exception is the technical
/// cause; it is logged, never returned to the client.
/// </summary>
public sealed class AccountNotFoundException(Exception innerException)
    : DomainException("The account no longer exists.", innerException);
