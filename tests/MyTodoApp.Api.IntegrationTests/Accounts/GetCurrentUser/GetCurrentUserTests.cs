using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Api.IntegrationTests.Accounts.GetCurrentUser;

/// <summary>Endpoint 4, <c>GET /api/v1/auth/me</c> (SPEC 4.4).</summary>
public sealed class GetCurrentUserTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetMe_SignedIn_Returns200WithIdAndEmailOnly()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetAsync(AuthApi.MePath, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var properties = body.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        Assert.Equal(
            new Dictionary<string, string?> { ["id"] = user.Id.ToString(), ["email"] = user.Email },
            properties);
    }

    [Fact]
    public async Task GetMe_Anonymous_Returns401ProblemDetailsWithoutRedirect()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetAsync(AuthApi.MePath, Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task GetMe_TamperedCookie_Returns401()
    {
        using var client = factory.CreateCookieClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, AuthApi.MePath);
        request.Headers.Add(HeaderNames.Cookie, AuthApi.CookieName + "=not-a-valid-ticket");

        using var response = await client.Http.SendAsync(request, Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetMe_TwoSignedInUsers_EachSeesOnlyThemselves()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        var firstUser = await first.RegisterAndLoginAsync(factory);
        var secondUser = await second.RegisterAndLoginAsync(factory);

        using var firstMe = await first.Http.GetAsync(AuthApi.MePath, Ct);
        using var secondMe = await second.Http.GetAsync(AuthApi.MePath, Ct);

        var firstBody = await firstMe.Content.ReadAsStringAsync(Ct);
        var secondBody = await secondMe.Content.ReadAsStringAsync(Ct);
        Assert.Contains(firstUser.Id.ToString(), firstBody, StringComparison.Ordinal);
        Assert.DoesNotContain(secondUser.Email, firstBody, StringComparison.Ordinal);
        Assert.Contains(secondUser.Id.ToString(), secondBody, StringComparison.Ordinal);
        Assert.DoesNotContain(firstUser.Email, secondBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetMe_UserDeletedElsewhereWhileCookieValid_Returns401()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var stored = await userManager.FindByIdAsync(user.Id.ToString());
            Assert.True((await userManager.DeleteAsync(stored!)).Succeeded);
        }

        using var response = await client.Http.GetAsync(AuthApi.MePath, Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
