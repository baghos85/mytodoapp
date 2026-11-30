using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyTodoApp.Api.Common;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.Common;

/// <summary>
/// Single-task writes (SPEC 4.6, endpoints 11 and 13 to 16) whose task or list is deleted on another device between
/// the read and the save (#80): <c>404</c> like any missing task or list (SPEC 4.1), and nothing is saved.
/// </summary>
public sealed class ConcurrentDeleteTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string PrivateTitle = "Very private title";
    private const string TaskNotFound = "Task not found.";
    private const string ListNotFound = "List not found.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The other device deletes the task alone, its list (with its tasks, like endpoint 9), or the target list of a move.
    [Theory]
    [InlineData("create", "list", ListNotFound)]
    [InlineData("update", "task", TaskNotFound)]
    [InlineData("update", "list", TaskNotFound)]
    [InlineData("move", "task", TaskNotFound)]
    [InlineData("move", "list", TaskNotFound)]
    [InlineData("move", "target", ListNotFound)]
    [InlineData("complete", "task", TaskNotFound)]
    [InlineData("complete", "list", TaskNotFound)]
    [InlineData("uncomplete", "task", TaskNotFound)]
    [InlineData("uncomplete", "list", TaskNotFound)]
    [InlineData("delete", "task", TaskNotFound)]
    [InlineData("delete", "list", TaskNotFound)]
    public async Task TaskWrite_TaskOrListDeletedOnAnotherDeviceMeanwhile_Returns404AndSavesNothing(
        string write, string deleted, string expectedDetail)
    {
        var logs = new CapturingLoggerProvider();
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, WritesTask);
        await using var raceHost = race.CreateHost(factory);
        await using var host = raceHost.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = host.CreateCookieClient(factory.Time);
        await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        var target = await client.Http.CreateListOkAsync("Home");
        var task = await client.Http.CreateTaskOkAsync(list.Id, "Task");
        if (write == "uncomplete")
        {
            using var complete = await client.Http.CompleteTaskAsync(task.Id);
            Assert.Equal(HttpStatusCode.NoContent, complete.StatusCode);
        }

        var before = await client.Http.GetTaskOkAsync(task.Id);
        var body = before.ToUpdateBody() with { Title = PrivateTitle };
        race.Sql = deleted switch
        {
            "task" => $"DELETE FROM Tasks WHERE Id = '{task.Id}'",
            "list" => DeleteListSql(list.Id),
            _ => DeleteListSql(target.Id),
        };

        using var response = write switch
        {
            "create" => await client.Http.CreateTaskAsync(list.Id, new { title = PrivateTitle }),
            "update" => await client.Http.UpdateTaskAsync(task.Id, body),
            "move" => await client.Http.UpdateTaskAsync(task.Id, body with { ListId = target.Id }),
            "complete" => await client.Http.CompleteTaskAsync(task.Id),
            "uncomplete" => await client.Http.UncompleteTaskAsync(task.Id),
            _ => await client.Http.DeleteTaskAsync(task.Id),
        };

        Assert.Equal(1, race.Fired);
        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal(expectedDetail, problem.GetProperty("detail").GetString());
        // Only the other device's delete happened.
        if (deleted == "target")
        {
            Assert.Equal(before, await client.Http.GetTaskOkAsync(task.Id));
        }
        else
        {
            Assert.Null(await TasksApi.FindTaskAsync(factory, task.Id));
        }

        Assert.Equal(deleted == "target" ? 1 : 0, await TaskListsApi.CountTasksAsync(factory, list.Id));
        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, target.Id));
        // The cause is logged (it could also be a bug that looks like this race), without user data.
        var entry = Assert.Single(logs.Entries, e => e.Category == typeof(ExceptionHandler).FullName);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.NotNull(entry.Exception);
        Assert.DoesNotContain(
            logs.Entries,
            e => $"{e.Message} {e.Exception}".Contains(PrivateTitle, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateTask_AccountDeletedOnAnotherDeviceMeanwhile_Returns404()
    {
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, WritesTask);
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var inbox = await client.Http.GetInboxAsync();
        race.Sql = $"DELETE FROM TaskLists WHERE UserId = '{user.Id}'; DELETE FROM AspNetUsers WHERE Id = '{user.Id}';";

        using var response = await client.Http.CreateTaskAsync(inbox.Id, new { title = "Task" });

        Assert.Equal(1, race.Fired);
        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal(ListNotFound, problem.GetProperty("detail").GetString());
    }

    // Error 547 too, but not a deleted list: must stay an unexpected error.
    [Fact]
    public async Task CreateTask_OtherConstraintViolated_Returns500AndLogsError()
    {
        await ExecuteSqlAsync("ALTER TABLE Tasks ADD CONSTRAINT CK_Test CHECK (Title <> N'Violates CK_Test')", Ct);
        try
        {
            var logs = new CapturingLoggerProvider();
            await using var host = factory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
            using var client = host.CreateCookieClient(factory.Time);
            await client.RegisterAndLoginAsync(host);
            var inbox = await client.Http.GetInboxAsync();

            using var response = await client.Http.CreateTaskAsync(inbox.Id, new { title = "Violates CK_Test" });

            await AuthApi.ReadProblemAsync(response, HttpStatusCode.InternalServerError);
            var entry = Assert.Single(logs.Entries, e => e.Category == typeof(ExceptionHandler).FullName);
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, inbox.Id));
        }
        finally
        {
            // The database is shared by the class. Also when the test was cancelled.
            await ExecuteSqlAsync("ALTER TABLE Tasks DROP CONSTRAINT CK_Test", CancellationToken.None);
        }
    }

    private async Task ExecuteSqlAsync(string sql, CancellationToken ct)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static bool WritesTask(string sql) =>
        sql.StartsWith("INSERT INTO [Tasks]", StringComparison.Ordinal)
        || sql.StartsWith("UPDATE [Tasks]", StringComparison.Ordinal)
        || sql.StartsWith("DELETE FROM [Tasks]", StringComparison.Ordinal);

    private static string DeleteListSql(Guid listId) =>
        $"DELETE FROM Tasks WHERE ListId = '{listId}'; DELETE FROM TaskLists WHERE Id = '{listId}';";
}
