using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Accounts.Register;

/// <summary>Endpoint 1, <c>POST /api/v1/auth/register</c> (SPEC 4.4).</summary>
public sealed class RegisterTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_ValidEmailAndPassword_Returns200EmptyAndCreatesUserWithInbox()
    {
        using var client = factory.CreateCookieClient();
        var email = AuthApi.NewEmail();

        using var response = await client.Http.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        var userId = await AuthApi.FindUserIdAsync(factory, email);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await context.Users.AsNoTracking().SingleAsync(u => u.Id == userId, Ct);
        Assert.Equal(email, user.Email);
        Assert.Equal(email, user.UserName);
        var inbox = await context.TaskLists.AsNoTracking().SingleAsync(l => l.UserId == userId, Ct);
        Assert.True(inbox.IsDefault);
        Assert.Equal(TaskList.InboxName, inbox.Name);
    }

    [Fact]
    public async Task Register_ValidRequest_DoesNotSignIn()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.RegisterAsync(AuthApi.NewEmail());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(AuthApi.AuthSetCookie(response));
        using var me = await client.Http.GetAsync(AuthApi.MePath, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("")]
    public async Task Register_InvalidEmail_Returns400WithInvalidEmail(string email)
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.RegisterAsync(email);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.NotEmpty(AuthApi.Errors(problem, "InvalidEmail"));
    }

    [Fact]
    public async Task Register_EmailLongerThan256Characters_Returns400WithInvalidEmailAndCreatesNothing()
    {
        using var client = factory.CreateCookieClient();
        var email = new string('a', 257 - "@example.com".Length) + "@example.com";

        using var response = await client.Http.RegisterAsync(email);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains("The email must be at most 256 characters.", AuthApi.Errors(problem, "InvalidEmail"));
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.Users.AnyAsync(u => u.Email == email, Ct));
    }

    [Theory]
    [InlineData("Short1A", "PasswordTooShort")]
    [InlineData("alllowercase1", "PasswordRequiresUpper")]
    [InlineData("ALLUPPERCASE1", "PasswordRequiresLower")]
    [InlineData("NoDigitsHere", "PasswordRequiresDigit")]
    public async Task Register_WeakPassword_Returns400WithIdentityErrorCode(string password, string expectedCode)
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.RegisterAsync(AuthApi.NewEmail(), password);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.NotEmpty(AuthApi.Errors(problem, expectedCode));
    }

    [Fact]
    public async Task Register_PasswordWithoutSymbol_IsAccepted()
    {
        using var client = factory.CreateCookieClient();

        // 8 characters, upper, lower, digit, no non-alphanumeric (SPEC 5.5).
        using var response = await client.Http.RegisterAsync(AuthApi.NewEmail(), "Abcdefg1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Register_EmailOfAnotherUserInOtherCase_Returns400WithDuplicateUserName()
    {
        using var client = factory.CreateCookieClient();
        var email = AuthApi.NewEmail();
        using (var first = await client.Http.RegisterAsync(email))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using var response = await client.Http.RegisterAsync(email.ToUpperInvariant());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        // Identity error codes as keys, unchanged (not camelCased).
        Assert.NotEmpty(AuthApi.Errors(problem, "DuplicateUserName"));
        Assert.NotEmpty(AuthApi.Errors(problem, "DuplicateEmail"));
    }

    [Fact]
    public async Task Register_MissingPasswordProperty_Returns400ProblemDetails()
    {
        using var client = factory.CreateCookieClient();
        using var content = new StringContent("""{"email": "a@example.com"}""", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.Http.PostAsync(AuthApi.RegisterPath, content, Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
