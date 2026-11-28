using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Accounts.GetCurrentUser;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Accounts.GetCurrentUser;

/// <summary>
/// Endpoint 4, <c>GET /api/v1/auth/me</c>: <c>200 { id, email }</c>; <c>401</c> if not signed in or if the user no
/// longer exists (account deleted on another device while this cookie was still valid).
/// </summary>
public static class GetCurrentUserEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/me", HandleAsync)
            .RequireAuthorization()
            .WithName("GetCurrentUser");

    internal static async Task<Results<Ok<CurrentUserDto>, UnauthorizedHttpResult>> HandleAsync(
        IQueryHandler<GetCurrentUserQuery, CurrentUserDto?> handler,
        CancellationToken ct)
    {
        var user = await handler.HandleAsync(new GetCurrentUserQuery(), ct);
        return user is null ? TypedResults.Unauthorized() : TypedResults.Ok(user);
    }
}
