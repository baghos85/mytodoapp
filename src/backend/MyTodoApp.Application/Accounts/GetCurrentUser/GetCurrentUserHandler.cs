using MyTodoApp.Application.Common;

namespace MyTodoApp.Application.Accounts.GetCurrentUser;

/// <summary>
/// Returns the signed-in user's id and email, or <c>null</c> if the user no longer exists (e.g. the account was
/// deleted on another device while this cookie was still valid); the endpoint answers <c>401</c> then.
/// </summary>
public sealed class GetCurrentUserHandler(ICurrentUser currentUser, IIdentityService identityService)
    : IQueryHandler<GetCurrentUserQuery, CurrentUserDto?>
{
    public async Task<CurrentUserDto?> HandleAsync(GetCurrentUserQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var email = await identityService.FindEmailAsync(userId, ct);
        return email is null ? null : new CurrentUserDto(userId, email);
    }
}
