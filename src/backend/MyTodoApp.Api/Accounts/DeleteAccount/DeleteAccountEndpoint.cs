using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MyTodoApp.Api.Common;
using MyTodoApp.Application.Accounts.DeleteAccount;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Api.Accounts.DeleteAccount;

/// <summary>
/// Endpoint 21, <c>DELETE /api/v1/auth/me</c> (rate-limited): verifies the password, deletes the account and all its
/// data, then signs out (cookie expired). <c>204</c>; <c>400 errors.password</c> if missing (also with no body at
/// all) or wrong; <c>401</c> if not signed in or if the user no longer exists (like <c>GET /me</c>).
/// The body check runs first, so a deleted user (cookie still valid) without a body gets <c>400</c>, not <c>401</c>.
/// </summary>
public static class DeleteAccountEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapDelete("/me", HandleAsync)
            .RequireAuthorization()
            .RequireRateLimiting(RateLimitingSetup.AuthPolicy).WithName("DeleteAccount");

    // DELETE has no inferred body in Minimal APIs, so [FromBody] is explicit (SPEC 4.4). Nullable, so a request
    // without a body gets the same errors.password as {} instead of the framework's "body required" 400.
    internal static async Task<Results<NoContent, UnauthorizedHttpResult>> HandleAsync(
        [FromBody] DeleteAccountRequest? request,
        ICommandHandler<DeleteAccountCommand, bool> handler,
        SignInManager<User> signInManager,
        CancellationToken ct)
    {
        if (request?.Password is not { } password)
        {
            throw new DomainValidationException("password", DeleteAccountRequest.PasswordRequiredMessage);
        }

        if (!await handler.HandleAsync(new DeleteAccountCommand(password), ct))
        {
            return TypedResults.Unauthorized();
        }

        await signInManager.SignOutAsync();
        return TypedResults.NoContent();
    }
}
