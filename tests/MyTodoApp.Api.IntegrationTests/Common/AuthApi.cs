using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Helpers for the auth endpoints (SPEC 4.4): a cookie-aware client with <c>BaseAddress = https://localhost</c>
/// (the cookie is <c>Secure</c>), and register / login calls. Each test uses its own users (<see cref="NewEmail"/>).
/// </summary>
public static class AuthApi
{
    public const string Prefix = "/api/v1/auth";
    public const string RegisterPath = Prefix + "/register";
    public const string CookieLoginPath = Prefix + "/login?useCookies=true";
    public const string LogoutPath = Prefix + "/logout";
    public const string MePath = Prefix + "/me";
    public const string CookieName = "MyTodoApp.Auth";
    public const string Password = "Secret123";
    public const string ProblemJson = "application/problem+json";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    /// <summary>A client that keeps cookies (decided with <paramref name="time"/>) and never follows redirects.</summary>
    public static CookieClient CreateCookieClient(this WebApplicationFactory<Program> factory, TimeProvider time)
    {
        var cookies = new TestCookieHandler(time);
        return new CookieClient(factory.CreateDefaultClient(new Uri("https://localhost"), cookies), cookies);
    }

    public static CookieClient CreateCookieClient(this ApiFactory factory) => factory.CreateCookieClient(factory.Time);

    public static Task<HttpResponseMessage> RegisterAsync(this HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync(RegisterPath, new { email, password }, Ct);

    public static Task<HttpResponseMessage> LoginAsync(
        this HttpClient client, string email, string password = Password, string path = CookieLoginPath) =>
        client.PostAsJsonAsync(path, new { email, password }, Ct);

    /// <summary>Registers a new user and signs <paramref name="client"/> in as them (asserting both succeed).</summary>
    public static async Task<TestUser> RegisterAndLoginAsync(
        this CookieClient client, WebApplicationFactory<Program> factory, string password = Password)
    {
        var email = NewEmail();
        using (var register = await client.Http.RegisterAsync(email, password))
        {
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        }

        using (var login = await client.Http.LoginAsync(email, password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        Assert.True(client.Cookies.Cookies.ContainsKey(CookieName));
        return new TestUser(await FindUserIdAsync(factory, email), email, password);
    }

    public static async Task<Guid> FindUserIdAsync(WebApplicationFactory<Program> factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var normalized = email.ToUpperInvariant();
        return await context.Users.Where(u => u.NormalizedEmail == normalized).Select(u => u.Id).SingleAsync(Ct);
    }

    /// <summary>Sends <c>DELETE /auth/me</c> with a JSON body (raw, so tests can send malformed or empty bodies).</summary>
    public static Task<HttpResponseMessage> DeleteMeAsync(this HttpClient client, string jsonBody)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, MePath)
        {
            Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json"),
        };
        return client.SendAsync(request, Ct);
    }

    public static Task<HttpResponseMessage> DeleteMeWithPasswordAsync(this HttpClient client, string password) =>
        client.DeleteMeAsync(JsonSerializer.Serialize(new { password }));

    /// <summary>The <c>Set-Cookie</c> for the auth cookie in <paramref name="response"/>, or <c>null</c>.</summary>
    public static SetCookieHeaderValue? AuthSetCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues(HeaderNames.SetCookie, out var values)
            ? SetCookieHeaderValue.ParseList(values.ToList()).SingleOrDefault(c => c.Name == CookieName)
            : null;

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var root = document.RootElement.Clone();
        Assert.Equal((int)expectedStatus, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));
        return root;
    }

    /// <summary>The messages of <c>errors[field]</c> in a ValidationProblemDetails body.</summary>
    public static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();
}

/// <summary>An <see cref="HttpClient"/> and its cookie jar.</summary>
public sealed class CookieClient(HttpClient http, TestCookieHandler cookies) : IDisposable
{
    public HttpClient Http { get; } = http;

    public TestCookieHandler Cookies { get; } = cookies;

    public void Dispose() => Http.Dispose();
}

public sealed record TestUser(Guid Id, string Email, string Password);
