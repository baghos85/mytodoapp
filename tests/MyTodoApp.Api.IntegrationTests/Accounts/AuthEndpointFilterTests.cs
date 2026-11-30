using System.Net;
using System.Text;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Accounts;

/// <summary>
/// Only register, login, logout and GET/DELETE me exist under <c>/api/v1/auth</c> (SPEC 4.4): every other endpoint
/// that <c>MapIdentityApi</c> maps answers <c>404</c> ProblemDetails like an unknown route, signed in or not, with or
/// without a body.
/// </summary>
public sealed class AuthEndpointFilterTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string?> UnsupportedEndpoints => new()
    {
        { "POST", "/refresh", """{"refreshToken": "x"}""" },
        { "POST", "/refresh", null },
        { "GET", "/confirmEmail?userId=00000000-0000-0000-0000-000000000001&code=x", null },
        { "GET", "/confirmEmail", null },
        { "POST", "/resendConfirmationEmail", """{"email": "a@example.com"}""" },
        { "POST", "/forgotPassword", """{"email": "a@example.com"}""" },
        { "POST", "/forgotPassword", "not json" },
        { "POST", "/resetPassword", """{"email": "a@example.com", "resetCode": "x", "newPassword": "Secret123"}""" },
        { "GET", "/manage/info", null },
        { "POST", "/manage/info", """{"newEmail": "b@example.com"}""" },
        { "POST", "/manage/2fa", """{"enable": true}""" },
        { "POST", "/manage/2fa", null },
        // Methods other than the one MapIdentityApi maps: 404 too, never 405 (SPEC 4.4).
        { "GET", "/refresh", null },
        { "GET", "/resendConfirmationEmail", null },
        { "GET", "/forgotPassword", null },
        { "GET", "/resetPassword", null },
        { "GET", "/manage/2fa", null },
        { "POST", "/confirmEmail", """{"userId": "x"}""" },
        { "DELETE", "/confirmEmail", null },
        { "PUT", "/refresh", """{"refreshToken": "x"}""" },
        { "PATCH", "/forgotPassword", """{"email": "a@example.com"}""" },
        { "DELETE", "/manage/info", null },
        { "PUT", "/manage/info", """{"newEmail": "b@example.com"}""" },
        { "DELETE", "/manage/2fa", null },
        { "OPTIONS", "/manage/info", null },
    };

    [Theory]
    [MemberData(nameof(UnsupportedEndpoints))]
    public async Task UnsupportedIdentityEndpoint_Anonymous_Returns404ProblemDetails(string method, string path, string? body)
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.SendAsync(Request(method, path, body), Ct);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Not Found", problem.GetProperty("title").GetString());
        Assert.Empty(response.Content.Headers.Allow);
    }

    [Theory]
    [InlineData("/refresh")]
    [InlineData("/confirmEmail")]
    [InlineData("/manage/info")]
    public async Task UnsupportedIdentityEndpoint_Head_Returns404(string path)
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.SendAsync(Request("HEAD", path, null), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
    }

    [Theory]
    [MemberData(nameof(UnsupportedEndpoints))]
    public async Task UnsupportedIdentityEndpoint_SignedIn_Returns404AndChangesNothing(string method, string path, string? body)
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendAsync(Request(method, path, body), Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        using var me = await client.Http.GetAsync(AuthApi.MePath, Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains(user.Email, await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>
    /// Guard for a future Identity version: unsupported endpoints match every method, so one sharing a route with a
    /// supported endpoint, or two of them on one route with the same order, would make routing ambiguous (500).
    /// </summary>
    [Fact]
    public void UnsupportedIdentityEndpoints_DoNotShareRouteWithSupportedOrTieWithEachOther()
    {
        var authEndpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => (Route: e.RoutePattern.RawText?.TrimEnd('/') ?? string.Empty, Endpoint: e))
            .Where(e => e.Route.StartsWith(AuthApi.Prefix + "/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var unsupported = authEndpoints
            .Where(e => e.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is null)
            .ToList();
        var supportedRoutes = authEndpoints
            .Where(e => e.Endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is not null)
            .Select(e => e.Route)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(unsupported, e => e.Route.EndsWith("/refresh", StringComparison.Ordinal));
        Assert.Contains(AuthApi.RegisterPath, supportedRoutes);
        Assert.Empty(unsupported.Where(e => supportedRoutes.Contains(e.Route)).Select(e => e.Route));
        var ties = unsupported
            .GroupBy(e => (Route: e.Route.ToUpperInvariant(), e.Endpoint.Order))
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
        Assert.Empty(ties);
    }

    [Fact]
    public async Task OpenApiDocument_ListsOnlySupportedAuthEndpoints()
    {
        using var client = factory.CreateClient();

        var document = await client.GetStringAsync("/openapi/v1.json", Ct);

        Assert.Contains("\"/api/v1/auth/register\"", document, StringComparison.Ordinal);
        Assert.Contains("\"/api/v1/auth/login\"", document, StringComparison.Ordinal);
        Assert.Contains("\"/api/v1/auth/logout\"", document, StringComparison.Ordinal);
        Assert.Contains("\"/api/v1/auth/me\"", document, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v1/auth/refresh", document, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v1/auth/manage", document, StringComparison.Ordinal);
        Assert.DoesNotContain("/api/v1/auth/confirmEmail", document, StringComparison.Ordinal);
    }

    private static HttpRequestMessage Request(string method, string path, string? body) =>
        new(new HttpMethod(method), AuthApi.Prefix + path)
        {
            Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json"),
        };
}
