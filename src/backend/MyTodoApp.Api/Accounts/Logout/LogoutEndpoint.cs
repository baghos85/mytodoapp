using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Api.Accounts.Logout;

/// <summary>
/// Endpoint 3, <c>POST /api/v1/auth/logout</c> (anonymous, idempotent): signs out and expires the cookie;
/// <c>204</c> whether or not the caller was signed in. No handler: there is no Application logic.
/// </summary>
public static class LogoutEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/logout", HandleAsync)
            .AllowAnonymous()
            .WithName("Logout");

    internal static async Task<NoContent> HandleAsync(SignInManager<User> signInManager)
    {
        await signInManager.SignOutAsync();
        return TypedResults.NoContent();
    }
}
