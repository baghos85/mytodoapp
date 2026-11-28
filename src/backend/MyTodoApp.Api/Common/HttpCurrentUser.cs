using System.Security.Claims;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Common;

/// <summary>
/// <see cref="ICurrentUser"/> from the request's claims (<see cref="ClaimTypes.NameIdentifier"/>), whatever
/// authentication scheme produced them (SPEC 7.1). The only code that reads <c>HttpContext.User</c>.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public Guid UserId
    {
        get
        {
            var value = httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var userId)
                ? userId
                : throw new InvalidOperationException(
                    "The request has no authenticated user. ICurrentUser may only be used behind RequireAuthorization().");
        }
    }
}
