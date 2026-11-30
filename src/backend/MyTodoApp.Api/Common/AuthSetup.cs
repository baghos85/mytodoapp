using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.Common;

/// <summary>
/// ASP.NET Core Identity with the application cookie only (SPEC 7.1, 10.2, ADR-010). Deliberately
/// <c>AddIdentityCore</c> + <c>AddIdentityCookies</c>, not <c>AddIdentityApiEndpoints</c> (which also registers the
/// bearer scheme). This and the sign-in/sign-out calls in the auth endpoints are the only cookie-specific code;
/// everything else uses <c>RequireAuthorization()</c> and <see cref="ICurrentUser"/>.
/// </summary>
public static class AuthSetup
{
    public const string CookieName = "MyTodoApp.Auth";

    public static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(14);

    /// <summary>
    /// How often a cookie is re-checked against the user's security stamp (SPEC 7.2, ADR-010 update 2026-11-30):
    /// a deleted account's cookie (or one issued before a stamp change) stops working within this time. Cookies stay
    /// stateless in v1, so sign-out only deletes the cookie on that device; a copy made earlier stays valid until it
    /// expires.
    /// </summary>
    public static readonly TimeSpan SecurityStampValidationInterval = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddApiAuth(this IServiceCollection services)
    {
        services.AddIdentityCore<User>(ConfigureIdentity)
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddApiEndpoints()
            .AddUserValidator<MaxLengthUserValidator>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(ConfigureCookie);
        services.Configure<SecurityStampValidatorOptions>(
            options => options.ValidationInterval = SecurityStampValidationInterval);
        services.AddAuthorization();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        return services;
    }

    // Password rules: SPEC 5.5. Lockout: SPEC 5.6 (5 failed logins -> 5 minutes).
    private static void ConfigureIdentity(IdentityOptions options)
    {
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredUniqueChars = 1;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);

        options.User.RequireUniqueEmail = true;

        // No email confirmation in v1 (SPEC 8).
        options.SignIn.RequireConfirmedEmail = false;
        options.SignIn.RequireConfirmedAccount = false;
    }

    private static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.Cookie.Name = CookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.Path = "/";
        options.Cookie.Domain = null;
        options.ExpireTimeSpan = CookieLifetime;
        options.SlidingExpiration = true;

        // An API never redirects to a login page: 401 / 403 with a ProblemDetails body (status code pages).
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }
}
