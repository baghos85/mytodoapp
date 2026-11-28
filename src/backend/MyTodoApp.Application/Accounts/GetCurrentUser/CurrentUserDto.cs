namespace MyTodoApp.Application.Accounts.GetCurrentUser;

/// <summary>Response of <c>GET /api/v1/auth/me</c> (SPEC 4.4): <c>{ "id": uuid, "email": string }</c>.</summary>
public sealed record CurrentUserDto(Guid Id, string Email);
