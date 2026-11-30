using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using MyTodoApp.Api.Common;

namespace MyTodoApp.Api.Accounts;

/// <summary>
/// The allow-list for the <c>/api/v1/auth</c> group (SPEC 4.4, 10.2): only register, login, logout and
/// <c>GET</c>/<c>DELETE me</c> exist in v1; every other endpoint that <c>MapIdentityApi</c> maps answers <c>404</c>.
/// Login without <c>useCookies=true</c> answers <c>400</c> before Identity runs, so the (unregistered) bearer
/// scheme is never reached.
/// <para>
/// Two parts: <see cref="ConfigureIdentityEndpoint"/> (a convention on the <c>MapIdentityApi</c> endpoints) replaces
/// each unsupported endpoint's handler with a plain <c>404</c> for every HTTP method (no <c>405</c>) and makes it
/// anonymous, because an endpoint filter runs only after authorization and parameter binding (it would answer
/// <c>401</c> or <c>400</c> instead); it also
/// puts register and login under the <see cref="RateLimitingSetup.AuthPolicy"/> rate limit. The filter itself
/// (<see cref="InvokeAsync"/>) re-checks the allow-list for every endpoint of the group and enforces cookie login.
/// </para>
/// </summary>
internal sealed class AuthEndpointFilter : IEndpointFilter
{
    public const string Prefix = "/api/v1/auth";
    public const string CookieLoginOnlyDetail = "Only cookie login is supported.";

    private const string RegisterRoute = Prefix + "/register";
    private const string LoginRoute = Prefix + "/login";

    private static readonly HashSet<(string Method, string Route)> Allowed =
    [
        (HttpMethods.Post, RegisterRoute),
        (HttpMethods.Post, LoginRoute),
        (HttpMethods.Post, Prefix + "/logout"),
        (HttpMethods.Get, Prefix + "/me"),
        (HttpMethods.Delete, Prefix + "/me"),
    ];

    private static readonly string[] MethodOrder =
        [HttpMethods.Get, HttpMethods.Post, HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete];

    public static bool IsAllowed(string method, string? route) =>
        route is not null && Allowed.Contains((method.ToUpperInvariant(), route.TrimEnd('/')));

    /// <summary>Convention for the endpoints returned by <c>MapIdentityApi</c>.</summary>
    public static void ConfigureIdentityEndpoint(EndpointBuilder builder)
    {
        if (builder is not RouteEndpointBuilder endpoint)
        {
            return;
        }

        var route = endpoint.RoutePattern.RawText;
        var methods = endpoint.Metadata.OfType<HttpMethodMetadata>().LastOrDefault()?.HttpMethods ?? [];
        if (methods.Count > 0 && methods.All(method => IsAllowed(method, route)))
        {
            // Register's errors are keyed by Identity error codes (SPEC 4.4), not by field names.
            endpoint.Metadata.Add(ValidationErrorKeys.KeepKeysMetadata.Instance);
            if (route?.TrimEnd('/') is RegisterRoute or LoginRoute)
            {
                endpoint.Metadata.Add(new EnableRateLimitingAttribute(RateLimitingSetup.AuthPolicy));
            }

            return;
        }

        // Not part of v1: answer like an unknown route (status code pages add the ProblemDetails body), before
        // authorization (manage/* requires a user) and before binding its request body. A RequestDelegate set by
        // a convention replaces the generated handler.
        endpoint.Metadata.Add(new AllowAnonymousAttribute());
        endpoint.Metadata.Add(new ExcludeFromDescriptionAttribute());
        endpoint.RequestDelegate = NotFoundAsync;

        // Match every HTTP method, so other methods get 404 too instead of 405 with an Allow header.
        RemoveHttpMethodMetadata(endpoint);

        // MapIdentityApi maps GET and POST /manage/info as two endpoints: without their methods they would tie
        // (AmbiguousMatchException, 500). The original method is unique per route, so it orders them.
        endpoint.Order = UnsupportedEndpointOrder(methods);
    }

    private static void RemoveHttpMethodMetadata(RouteEndpointBuilder endpoint)
    {
        for (var i = endpoint.Metadata.Count - 1; i >= 0; i--)
        {
            if (endpoint.Metadata[i] is IHttpMethodMetadata)
            {
                endpoint.Metadata.RemoveAt(i);
            }
        }
    }

    private static int UnsupportedEndpointOrder(IReadOnlyList<string> methods)
    {
        var index = methods.Count == 0 ? -1 : Array.IndexOf(MethodOrder, methods[0].ToUpperInvariant());
        return index < 0 ? MethodOrder.Length : index;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var route = (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        if (!IsAllowed(httpContext.Request.Method, route))
        {
            return TypedResults.NotFound();
        }

        if (route?.TrimEnd('/') == LoginRoute && !IsCookieLogin(httpContext.Request.Query["useCookies"]))
        {
            return TypedResults.Problem(detail: CookieLoginOnlyDetail, statusCode: StatusCodes.Status400BadRequest);
        }

        return await next(context);
    }

    // Exactly one value that parses as true ("true", case-insensitive), as Identity's own bool? binding reads it.
    private static bool IsCookieLogin(Microsoft.Extensions.Primitives.StringValues values) =>
        values.Count == 1 && bool.TryParse(values[0], out var useCookies) && useCookies;

    private static Task NotFoundAsync(HttpContext httpContext)
    {
        httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
}
