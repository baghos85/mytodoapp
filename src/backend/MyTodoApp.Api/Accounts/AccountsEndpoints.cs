using MyTodoApp.Api.Accounts.DeleteAccount;
using MyTodoApp.Api.Accounts.GetCurrentUser;
using MyTodoApp.Api.Accounts.Logout;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Api.Accounts;

public static class AccountsEndpoints
{
    /// <summary>
    /// The <c>/api/v1/auth</c> group (SPEC 4.4): register and login from <c>MapIdentityApi</c> (everything else it maps
    /// answers <c>404</c>, see <see cref="AuthEndpointFilter"/>), plus our logout, <c>GET me</c> and <c>DELETE me</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(AuthEndpointFilter.Prefix)
            .WithTags("Accounts")
            .AddEndpointFilter<AuthEndpointFilter>();

        group.MapIdentityApi<User>().Add(AuthEndpointFilter.ConfigureIdentityEndpoint);

        LogoutEndpoint.Map(group);
        GetCurrentUserEndpoint.Map(group);
        DeleteAccountEndpoint.Map(group);

        return endpoints;
    }
}
