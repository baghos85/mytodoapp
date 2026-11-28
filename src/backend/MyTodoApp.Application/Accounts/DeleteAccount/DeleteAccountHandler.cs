using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Accounts.DeleteAccount;

/// <summary>
/// Verifies the password, then permanently deletes the user's tasks, lists and Identity user in one transaction
/// (SPEC 4.4 endpoint 21, ADR-014). Logs the deletion with the user id only (no email, SPEC 10.11).
/// The endpoint signs the user out afterwards.
/// </summary>
public sealed partial class DeleteAccountHandler(
    ICurrentUser currentUser,
    IIdentityService identityService,
    ILogger<DeleteAccountHandler> logger) : ICommandHandler<DeleteAccountCommand>
{
    public const string IncorrectPasswordMessage = "Incorrect password.";

    /// <exception cref="DomainValidationException">The password is wrong (field <c>password</c>); nothing is deleted.</exception>
    public async Task HandleAsync(DeleteAccountCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (!await identityService.CheckPasswordAsync(userId, command.Password, ct))
        {
            throw new DomainValidationException("password", IncorrectPasswordMessage);
        }

        await identityService.DeleteUserAndDataAsync(userId, ct);
        LogAccountDeleted(userId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account {UserId} deleted")]
    private partial void LogAccountDeleted(Guid userId);
}
