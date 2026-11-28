using System.ComponentModel.DataAnnotations;

namespace MyTodoApp.Api.Accounts.DeleteAccount;

/// <summary>Body of <c>DELETE /api/v1/auth/me</c> (SPEC 4.4 endpoint 21): the current password.</summary>
public sealed record DeleteAccountRequest(
    [property: Required(ErrorMessage = DeleteAccountRequest.PasswordRequiredMessage)] string? Password)
{
    public const string PasswordRequiredMessage = "Password is required.";
}
