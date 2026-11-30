using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Accounts.DeleteAccount;

/// <summary>
/// Verifies the password, then permanently deletes the user's tasks, lists and Identity user in one transaction
/// (SPEC 4.4 endpoint 21, ADR-014). Logs the deletion with the user id only (no email, SPEC 10.11).
/// Returns <c>false</c> without deleting anything if the user no longer exists (account deleted on another device
/// while this cookie was still valid); the endpoint answers <c>401</c> then, like <c>GET /me</c>.
/// The endpoint signs the user out after a deletion.
/// </summary>
public sealed partial class DeleteAccountHandler(
    ICurrentUser currentUser,
    IIdentityService identityService,
    ILogger<DeleteAccountHandler> logger) : ICommandHandler<DeleteAccountCommand, bool>
{
    public const string IncorrectPasswordMessage = "Incorrect password.";

    /// <returns><c>true</c> if the account was deleted; <c>false</c> if the user no longer exists.</returns>
    /// <exception cref="DomainValidationException">The password is wrong (field <c>password</c>); nothing is deleted.</exception>
    /// <exception cref="ConflictException">
    /// Another device added or deleted a task or list, or changed the user row, after it was read; nothing is deleted.
    /// Task edits and moves and list renames are not detected (SPEC 4.4).
    /// </exception>
    public async Task<bool> HandleAsync(DeleteAccountCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (!await identityService.UserExistsAsync(userId, ct))
        {
            return false;
        }

        if (!await identityService.CheckPasswordAsync(userId, command.Password, ct))
        {
            throw new DomainValidationException("password", IncorrectPasswordMessage);
        }

        await identityService.DeleteUserAndDataAsync(userId, ct);
        LogAccountDeleted(userId);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account {UserId} deleted")]
    private partial void LogAccountDeleted(Guid userId);
}
