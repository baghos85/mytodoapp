namespace MyTodoApp.Application.Accounts.DeleteAccount;

/// <summary>Endpoint 21, <c>DELETE /api/v1/auth/me</c>: delete the signed-in user's account, confirmed with the current password.</summary>
public sealed record DeleteAccountCommand(string Password);
