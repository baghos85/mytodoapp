using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Accounts.Logout;

/// <summary>Endpoint 3, <c>POST /api/v1/auth/logout</c> (SPEC 4.4).</summary>
public sealed class LogoutTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Logout_SignedIn_Returns204AndExpiresCookie()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.PostAsync(AuthApi.LogoutPath, content: null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = AuthApi.AuthSetCookie(response);
        Assert.NotNull(cookie);
        Assert.True(cookie.Expires < factory.Time.GetUtcNow());
        Assert.False(client.Cookies.Cookies.ContainsKey(AuthApi.CookieName));
        using var me = await client.Http.GetAsync(AuthApi.MePath, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Logout_NotSignedIn_Returns204()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.PostAsync(AuthApi.LogoutPath, content: null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Logout_NoBodyAndNoContentType_Returns204()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthApi.LogoutPath);

        using var response = await client.Http.SendAsync(request, Ct);

        Assert.Null(request.Content);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(client.Cookies.Cookies.ContainsKey(AuthApi.CookieName));
    }

    [Fact]
    public async Task Logout_OneUser_OtherUsersSessionStaysValid()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        await first.RegisterAndLoginAsync(factory);
        var secondUser = await second.RegisterAndLoginAsync(factory);

        using var response = await first.Http.PostAsync(AuthApi.LogoutPath, content: null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var me = await second.Http.GetAsync(AuthApi.MePath, Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains(secondUser.Email, await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
