using System.Net;
using Microsoft.Net.Http.Headers;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Accounts.Login;

/// <summary>Endpoint 2, <c>POST /api/v1/auth/login?useCookies=true</c> (SPEC 4.4, 5.6, 7.1).</summary>
public sealed class LoginTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_UseCookies_Returns200AndSetsSecureHttpOnlyStrictPersistentCookie()
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);

        using var response = await client.Http.LoginAsync(email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        var cookie = AuthApi.AuthSetCookie(response);
        Assert.NotNull(cookie);
        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal(SameSiteMode.Strict, cookie.SameSite);
        Assert.Equal("/", cookie.Path.ToString());
        Assert.False(cookie.Domain.HasValue);
        // Persistent, 14 days from the app's clock.
        Assert.Equal(factory.Time.GetUtcNow().AddDays(14), cookie.Expires);
    }

    [Fact]
    public async Task Login_UseCookies_CookieAuthenticatesLaterRequests()
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);
        using (var login = await client.Http.LoginAsync(email))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var me = await client.Http.GetAsync(AuthApi.MePath, Ct);

        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401Failed()
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);

        using var response = await client.Http.LoginAsync(email, "Wrong1234");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal("Failed", problem.GetProperty("detail").GetString());
        Assert.Null(AuthApi.AuthSetCookie(response));
    }

    [Fact]
    public async Task Login_UnknownEmail_Returns401Failed()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.LoginAsync(AuthApi.NewEmail());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal("Failed", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Login_AnotherUsersPassword_Returns401Failed()
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);
        var other = AuthApi.NewEmail();
        using (var register = await client.Http.RegisterAsync(other, "Other1234"))
        {
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        }

        using var response = await client.Http.LoginAsync(email, "Other1234");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal("Failed", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Login_FiveWrongPasswords_ReturnsLockedOutEvenWithCorrectPassword()
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var failed = await client.Http.LoginAsync(email, "Wrong1234");
            var problem = await AuthApi.ReadProblemAsync(failed, HttpStatusCode.Unauthorized);
            Assert.Equal("Failed", problem.GetProperty("detail").GetString());
        }

        using (var fifth = await client.Http.LoginAsync(email, "Wrong1234"))
        {
            var problem = await AuthApi.ReadProblemAsync(fifth, HttpStatusCode.Unauthorized);
            Assert.Equal("LockedOut", problem.GetProperty("detail").GetString());
        }

        using var correct = await client.Http.LoginAsync(email);
        var lockedOut = await AuthApi.ReadProblemAsync(correct, HttpStatusCode.Unauthorized);
        Assert.Equal("LockedOut", lockedOut.GetProperty("detail").GetString());
        Assert.Null(AuthApi.AuthSetCookie(correct));
    }

    [Fact]
    public async Task Login_LockedOutUser_DoesNotLockOutOtherUsers()
    {
        using var client = factory.CreateCookieClient();
        var lockedEmail = await RegisterAsync(client);
        var otherEmail = await RegisterAsync(client);
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var failed = await client.Http.LoginAsync(lockedEmail, "Wrong1234");
        }

        using var response = await client.Http.LoginAsync(otherEmail);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(AuthApi.Prefix + "/login")]
    [InlineData(AuthApi.Prefix + "/login?useCookies=false")]
    [InlineData(AuthApi.Prefix + "/login?useCookies=")]
    [InlineData(AuthApi.Prefix + "/login?useCookies=yes")]
    [InlineData(AuthApi.Prefix + "/login?useCookies=true&useCookies=false")]
    [InlineData(AuthApi.Prefix + "/login?useSessionCookies=true")]
    public async Task Login_WithoutUseCookiesTrue_Returns400CookieLoginOnlyAndNoTokenOrCookie(string path)
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);

        using var response = await client.Http.LoginAsync(email, path: path);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("Only cookie login is supported.", problem.GetProperty("detail").GetString());
        Assert.False(response.Headers.Contains(HeaderNames.SetCookie));
        Assert.False(problem.TryGetProperty("accessToken", out _));
    }

    [Fact]
    public async Task Login_UseCookiesTrueInOtherCase_IsAccepted()
    {
        using var client = factory.CreateCookieClient();
        var email = await RegisterAsync(client);

        using var response = await client.Http.LoginAsync(email, path: AuthApi.Prefix + "/login?useCookies=True");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<string> RegisterAsync(CookieClient client)
    {
        var email = AuthApi.NewEmail();
        using var response = await client.Http.RegisterAsync(email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return email;
    }
}
