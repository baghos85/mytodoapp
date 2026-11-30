using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using MyTodoApp.Api.Common;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.TaskLists.CreateTaskList;

/// <summary>Endpoint 7, <c>POST /api/v1/task-lists</c> (SPEC 4.5, 5.5).</summary>
public sealed class CreateTaskListTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string LengthMessage = "The name must be between 1 and 100 characters.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateList_ValidName_Returns201WithLocationAndDto()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateListAsync("  Groceries ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<TaskListJson>(Ct);
        Assert.NotNull(list);
        Assert.Equal($"/api/v1/task-lists/{list.Id}", response.Headers.Location?.OriginalString);
        var now = factory.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(new TaskListJson(list.Id, "Groceries", false, 0, 0, now, now), list);

        using var get = await client.Http.GetAsync(response.Headers.Location, Ct);
        Assert.Equal(list, await get.Content.ReadFromJsonAsync<TaskListJson>(Ct));
    }

    [Fact]
    public async Task CreateList_ValidName_ReturnsZeroCountsUnderContractFieldNames()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateListAsync("Groceries");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(
            ["id", "name", "isDefault", "openTaskCount", "completedTaskCount", "createdAt", "updatedAt"],
            body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(0, body.RootElement.GetProperty("openTaskCount").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("completedTaskCount").GetInt32());
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"name": null}""")]
    [InlineData("""{"name": ""}""")]
    [InlineData("""{"name": "   "}""")]
    public async Task CreateList_MissingOrBlankName_Returns400NameError(string body)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendJsonAsync(HttpMethod.Post, TaskListsApi.Prefix, body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["name"], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal([LengthMessage], AuthApi.Errors(problem, "name"));
        Assert.Single(await client.Http.GetListsOkAsync());
    }

    [Fact]
    public async Task CreateList_NameTooLongAfterTrim_Returns400NameError()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateListAsync(new string('a', 101));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([LengthMessage], AuthApi.Errors(problem, "name"));
    }

    [Fact]
    public async Task CreateList_100CharsWithSurroundingSpaces_Returns201()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var name = new string('a', 100);

        var list = await client.Http.CreateListOkAsync("  " + name + "  ");

        Assert.Equal(name, list.Name);
    }

    [Theory]
    [InlineData("Work")]
    [InlineData("WORK")]
    [InlineData("  work  ")]
    [InlineData("inbox")]
    public async Task CreateList_NameAlreadyUsedInAnyCasing_Returns409(string name)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        await client.Http.CreateListOkAsync("Work");

        using var response = await client.Http.CreateListAsync(name);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("A list with this name already exists.", problem.GetProperty("detail").GetString());
        Assert.Equal(2, (await client.Http.GetListsOkAsync()).Count);
    }

    [Fact]
    public async Task CreateList_101stList_Returns409LimitReached()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AddListsAsync(user.Id, TaskList.MaxListsPerUser - 2);
        await client.Http.CreateListOkAsync("Number 100");

        using var response = await client.Http.CreateListAsync("Number 101");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("You can have at most 100 lists.", problem.GetProperty("detail").GetString());
        Assert.Equal(100, (await client.Http.GetListsOkAsync()).Count);
    }

    [Fact]
    public async Task CreateList_NameUsedByAnotherUser_Returns201AndOtherUserDoesNotSeeIt()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        await first.RegisterAndLoginAsync(factory);
        await second.RegisterAndLoginAsync(factory);
        var firstList = await first.Http.CreateListOkAsync("Work");

        var secondList = await second.Http.CreateListOkAsync("Work");

        Assert.NotEqual(firstList.Id, secondList.Id);
        Assert.DoesNotContain(await first.Http.GetListsOkAsync(), l => l.Id == secondList.Id);
        Assert.DoesNotContain(await second.Http.GetListsOkAsync(), l => l.Id == firstList.Id);
    }

    [Fact]
    public async Task CreateList_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.CreateListAsync("Work");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    // The other device's cookie outlives the account by up to 5 minutes (SPEC 7.2); #83.
    [Fact]
    public async Task CreateList_AccountAlreadyDeletedOnAnotherDevice_Returns401AndSavesNothing()
    {
        using var other = factory.CreateCookieClient();
        var user = await other.RegisterAndLoginAsync(factory);
        using var client = factory.CreateCookieClient();
        using (var login = await client.Http.LoginAsync(user.Email))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using (var deleted = await other.Http.DeleteMeWithPasswordAsync(user.Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var response = await client.Http.CreateListAsync("Work");

        await AssertSameAsAnonymousAsync(response);
        Assert.Equal(0, await CountListsAsync(user.Id));
    }

    [Fact]
    public async Task CreateList_AccountDeletedOnAnotherDeviceMeanwhile_Returns401AndSavesNothing()
    {
        const string privateName = "Very private name";
        var logs = new CapturingLoggerProvider();
        var inserts = 0;
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            sql =>
            {
                var matches = sql.StartsWith("INSERT INTO [TaskLists]", StringComparison.Ordinal);
                inserts += matches ? 1 : 0;
                return matches;
            });
        await using var raceHost = race.CreateHost(factory);
        await using var host = raceHost.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        race.Sql = $"DELETE FROM TaskLists WHERE UserId = '{user.Id}'; DELETE FROM AspNetUsers WHERE Id = '{user.Id}';";

        using var response = await client.Http.CreateListAsync(privateName);

        Assert.Equal(1, race.Fired);
        await AssertSameAsAnonymousAsync(response);
        Assert.Equal(0, await CountListsAsync(user.Id));
        // Not retried.
        Assert.Equal(1, inserts);
        // The cause is logged (it could also be a bug that looks like this), without user data.
        var entry = Assert.Single(logs.Entries, e => e.Category == typeof(ExceptionHandler).FullName);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("FK_TaskLists_AspNetUsers_UserId", entry.Exception?.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(
            logs.Entries,
            e => $"{e.Message} {e.Exception}".Contains(privateName, StringComparison.Ordinal));
    }

    // Error 547 too, but not a deleted account: must stay an unexpected error.
    [Fact]
    public async Task CreateList_OtherConstraintViolated_Returns500AndLogsError()
    {
        await ExecuteSqlAsync("ALTER TABLE TaskLists ADD CONSTRAINT CK_Test CHECK (Name <> N'Violates CK_Test')", Ct);
        try
        {
            var logs = new CapturingLoggerProvider();
            await using var host = factory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
            using var client = host.CreateCookieClient(factory.Time);
            var user = await client.RegisterAndLoginAsync(host);

            using var response = await client.Http.CreateListAsync("Violates CK_Test");

            await AuthApi.ReadProblemAsync(response, HttpStatusCode.InternalServerError);
            var entry = Assert.Single(logs.Entries, e => e.Category == typeof(ExceptionHandler).FullName);
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.Equal(1, await CountListsAsync(user.Id));
        }
        finally
        {
            // The database is shared by the class. Also when the test was cancelled.
            await ExecuteSqlAsync("ALTER TABLE TaskLists DROP CONSTRAINT CK_Test", CancellationToken.None);
        }
    }

    /// <summary>
    /// The same <c>401</c> ProblemDetails as an anonymous request, and no <c>Set-Cookie</c> (like <c>GET</c> and
    /// <c>DELETE /auth/me</c> for a deleted user, which don't sign out).
    /// </summary>
    private async Task AssertSameAsAnonymousAsync(HttpResponseMessage response)
    {
        using var anonymous = factory.CreateCookieClient();
        using var expectedResponse = await anonymous.Http.CreateListAsync("Work");
        var expected = await AuthApi.ReadProblemAsync(expectedResponse, HttpStatusCode.Unauthorized);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);

        Assert.Equal(WithoutTraceId(expected), WithoutTraceId(problem));
        Assert.False(response.Headers.Contains(HeaderNames.SetCookie));
    }

    private static IEnumerable<string> WithoutTraceId(JsonElement problem) =>
        problem.EnumerateObject().Where(p => p.Name != "traceId").Select(p => p.ToString()).Order();

    private async Task<int> CountListsAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.TaskLists.CountAsync(l => l.UserId == userId, Ct);
    }

    private async Task ExecuteSqlAsync(string sql, CancellationToken ct)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task AddListsAsync(Guid userId, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        for (var i = 1; i <= count; i++)
        {
            context.TaskLists.Add(TaskList.Create(userId, $"List {i:D3}", factory.Time.GetUtcNow()));
        }

        await context.SaveChangesAsync(Ct);
        Assert.Equal(count + 1, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
    }
}
