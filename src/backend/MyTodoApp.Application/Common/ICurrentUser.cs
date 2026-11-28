namespace MyTodoApp.Application.Common;

/// <summary>
/// The signed-in user of the current request (SPEC 7.1, 10.3). The only way Application code learns who the user is:
/// handlers never read <c>HttpContext</c>, claims or cookies, so the API stays auth-scheme agnostic.
/// Implemented in Api from the request's claims; only used behind <c>RequireAuthorization()</c>.
/// </summary>
public interface ICurrentUser
{
    /// <summary>The current user's id.</summary>
    /// <exception cref="InvalidOperationException">The request is not authenticated.</exception>
    Guid UserId { get; }
}
