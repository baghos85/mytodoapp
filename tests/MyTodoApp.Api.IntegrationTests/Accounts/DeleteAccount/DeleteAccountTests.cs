using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Accounts.DeleteAccount;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Accounts.DeleteAccount;

/// <summary>Endpoint 21, <c>DELETE /api/v1/auth/me</c> (SPEC 4.4, 10.4, ADR-014).</summary>
public sealed class DeleteAccountTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeleteMe_CorrectPassword_Returns204DeletesAllDataAndExpiresCookie()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AddListWithTasksAsync(user.Id);

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = AuthApi.AuthSetCookie(response);
        Assert.NotNull(cookie);
        Assert.True(cookie.Expires < factory.Time.GetUtcNow());
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.Users.AnyAsync(u => u.Id == user.Id, Ct));
        Assert.False(await context.TaskLists.AnyAsync(l => l.UserId == user.Id, Ct));
        Assert.False(await context.Tasks.AnyAsync(t => t.UserId == user.Id, Ct));
    }

    [Fact]
    public async Task DeleteMe_Deleted_OldCookieNoLongerAuthenticates()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var oldCookie = AuthApi.CookieName + "=" + client.Cookies.Cookies[AuthApi.CookieName];
        using (var deleted = await client.Http.DeleteMeWithPasswordAsync(user.Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, AuthApi.MePath);
        request.Headers.Add(HeaderNames.Cookie, oldCookie);
        using var me = await client.Http.SendAsync(request, Ct);

        await AuthApi.ReadProblemAsync(me, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DeleteMe_OneUser_LeavesOtherUsersAccountListsAndTasksIntact()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        var firstUser = await first.RegisterAndLoginAsync(factory);
        var secondUser = await second.RegisterAndLoginAsync(factory);
        await AddListWithTasksAsync(firstUser.Id);
        await AddListWithTasksAsync(secondUser.Id);

        using var response = await first.Http.DeleteMeWithPasswordAsync(firstUser.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await context.Users.AnyAsync(u => u.Id == secondUser.Id, Ct));
            Assert.Equal(2, await context.TaskLists.CountAsync(l => l.UserId == secondUser.Id, Ct));
            Assert.Equal(3, await context.Tasks.CountAsync(t => t.UserId == secondUser.Id, Ct));
        }

        using var me = await second.Http.GetAsync(AuthApi.MePath, Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"password": null}""")]
    [InlineData("""{"password": ""}""")]
    public async Task DeleteMe_MissingPassword_Returns400PasswordRequiredAndDeletesNothing(string body)
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.DeleteMeAsync(body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        // camelCase key only (SPEC 4.1): the frontend reads errors.password[0].
        Assert.Equal(["password"], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Password is required."], AuthApi.Errors(problem, "password"));
        await AssertUserExistsAsync(user.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteMe_NoBody_Returns400PasswordRequiredAndDeletesNothing(bool withJsonContentType)
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        using var request = new HttpRequestMessage(HttpMethod.Delete, AuthApi.MePath);
        if (withJsonContentType)
        {
            request.Content = new StringContent(string.Empty, System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.Http.SendAsync(request, Ct);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["password"], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Password is required."], AuthApi.Errors(problem, "password"));
        await AssertUserExistsAsync(user.Id);
    }

    [Fact]
    public async Task DeleteMe_JsonNullBody_Returns400PasswordRequiredAndDeletesNothing()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.DeleteMeAsync("null");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["Password is required."], AuthApi.Errors(problem, "password"));
        await AssertUserExistsAsync(user.Id);
    }

    [Fact]
    public async Task DeleteMe_UserAlreadyDeletedWithCookieStillValid_Returns401()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var oldCookie = AuthApi.CookieName + "=" + client.Cookies.Cookies[AuthApi.CookieName];
        using (var deleted = await client.Http.DeleteMeWithPasswordAsync(user.Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var request = new HttpRequestMessage(HttpMethod.Delete, AuthApi.MePath)
        {
            Content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(new { password = user.Password }),
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add(HeaderNames.Cookie, oldCookie);
        using var response = await client.Http.SendAsync(request, Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DeleteMe_WrongPassword_Returns400IncorrectPasswordAndDeletesNothing()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AddListWithTasksAsync(user.Id);

        using var response = await client.Http.DeleteMeWithPasswordAsync("Wrong1234");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["Incorrect password."], AuthApi.Errors(problem, "password"));
        Assert.Null(AuthApi.AuthSetCookie(response));
        await AssertUserExistsAsync(user.Id);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(3, await context.Tasks.CountAsync(t => t.UserId == user.Id, Ct));
        using var me = await client.Http.GetAsync(AuthApi.MePath, Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task DeleteMe_AnotherUsersPassword_Returns400AndDeletesNeither()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        var firstUser = await first.RegisterAndLoginAsync(factory);
        var secondUser = await second.RegisterAndLoginAsync(factory, password: "Other1234");

        using var response = await first.Http.DeleteMeWithPasswordAsync(secondUser.Password);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["Incorrect password."], AuthApi.Errors(problem, "password"));
        await AssertUserExistsAsync(firstUser.Id);
        await AssertUserExistsAsync(secondUser.Id);
    }

    [Fact]
    public async Task DeleteMe_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.DeleteMeWithPasswordAsync(AuthApi.Password);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DeleteMe_CorrectPassword_LogsInformationWithUserIdAndNoEmailAnywhere()
    {
        var logs = new CapturingLoggerProvider();
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(logs.Entries, e => e.Category == typeof(DeleteAccountHandler).FullName);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("Account {UserId} deleted", entry.OriginalFormat);
        Assert.Contains(user.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains(user.Email, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains(user.Password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteMe_TaskDeletedOnAnotherDeviceAfterIdsWereRead_Returns204AndDeletesEverything()
    {
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, ConcurrentWriteInterceptor.DeletesFrom("Tasks"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        await AddListWithTasksAsync(user.Id);
        race.Sql = $"DELETE TOP (1) FROM Tasks WHERE UserId = '{user.Id}'";

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, race.Fired);
        await AssertUserAndDataDeletedAsync(user.Id);
    }

    [Fact]
    public async Task DeleteMe_TaskAddedOnAnotherDeviceBeforeListsDelete_RetriesAndReturns204()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("TaskLists"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        await AddListWithTasksAsync(user.Id);
        // Into the Inbox: the lists are not deleted yet, so the insert's foreign key check doesn't wait for this delete.
        race.Sql = $"""
            INSERT INTO Tasks (Id, UserId, ListId, Title, Priority, IsCompleted, CreatedAt, UpdatedAt)
            SELECT NEWID(), UserId, Id, N'From another device', 2, 0, SYSUTCDATETIME(), SYSUTCDATETIME()
            FROM TaskLists WHERE UserId = '{user.Id}' AND IsDefault = 1;
            """;

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, race.Fired);
        await AssertUserAndDataDeletedAsync(user.Id);
    }

    [Fact]
    public async Task DeleteMe_UserChangedOnAnotherDeviceOnce_RetriesAndReturns204()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("AspNetUsers"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        await AddListWithTasksAsync(user.Id);
        race.Sql = ChangeConcurrencyStampSql(user.Id);

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, race.Fired);
        await AssertUserAndDataDeletedAsync(user.Id);
    }

    [Fact]
    public async Task DeleteMe_UserChangedOnAnotherDeviceOnEveryAttempt_Returns409AndDeletesNothing()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("AspNetUsers"),
            everyTime: true);
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        await AddListWithTasksAsync(user.Id);
        race.Sql = ChangeConcurrencyStampSql(user.Id);

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal(AppDbContext.ConcurrentChangeMessage, problem.GetProperty("detail").GetString());
        Assert.Equal(2, race.Fired);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await context.Users.AnyAsync(u => u.Id == user.Id, Ct));
        Assert.Equal(2, await context.TaskLists.CountAsync(l => l.UserId == user.Id, Ct));
        Assert.Equal(3, await context.Tasks.CountAsync(t => t.UserId == user.Id, Ct));
    }

    // Like a sign-in on another device: Identity updates the user row, so the loaded ConcurrencyStamp is stale.
    private static string ChangeConcurrencyStampSql(Guid userId) =>
        $"UPDATE AspNetUsers SET ConcurrencyStamp = CONVERT(nvarchar(36), NEWID()) WHERE Id = '{userId}'";

    private async Task AssertUserAndDataDeletedAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.False(await context.TaskLists.AnyAsync(l => l.UserId == userId, Ct));
        Assert.False(await context.Tasks.AnyAsync(t => t.UserId == userId, Ct));
    }

    private async Task AssertUserExistsAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.True(await context.TaskLists.AnyAsync(l => l.UserId == userId && l.IsDefault, Ct));
    }

    // Adds a list with two tasks and one task in the Inbox: 2 lists and 3 tasks in total.
    private async Task AddListWithTasksAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = factory.Time.GetUtcNow();
        var inbox = await context.TaskLists.SingleAsync(l => l.UserId == userId && l.IsDefault, Ct);
        var list = TaskList.Create(userId, "Groceries", now);
        context.TaskLists.Add(list);
        context.Tasks.AddRange(
            TodoTask.Create(userId, list.Id, "Milk", null, null, TaskPriority.Medium, now),
            TodoTask.Create(userId, list.Id, "Bread", "Notes", new DateOnly(2026, 12, 1), TaskPriority.High, now),
            TodoTask.Create(userId, inbox.Id, "Call Bob", null, null, TaskPriority.Low, now));
        await context.SaveChangesAsync(Ct);
    }
}
