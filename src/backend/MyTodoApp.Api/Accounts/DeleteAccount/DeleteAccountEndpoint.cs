using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MyTodoApp.Api.Common;
using MyTodoApp.Application.Accounts.DeleteAccount;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Api.Accounts.DeleteAccount;

/// <summary>
/// Endpoint 21, <c>DELETE /api/v1/auth/me</c> (rate-limited): verifies the password, deletes the account and all its
/// data, then signs out (cookie expired). <c>204</c>; <c>400 errors.password</c> if missing or wrong.
/// </summary>
public static class DeleteAccountEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapDelete("/me", HandleAsync)
            .RequireAuthorization()
            .RequireRateLimiting(RateLimitingSetup.AuthPolicy).WithName("DeleteAccount");

    // DELETE has no inferred body in Minimal APIs, so [FromBody] is explicit (SPEC 4.4).
    internal static async Task<NoContent> HandleAsync(
        [FromBody] DeleteAccountRequest request,
        ICommandHandler<DeleteAccountCommand> handler,
        SignInManager<User> signInManager,
        CancellationToken ct)
    {
        await handler.HandleAsync(new DeleteAccountCommand(request.Password!), ct);
        await signInManager.SignOutAsync();
        return TypedResults.NoContent();
    }
}
