using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyTodoApp.Api.Common;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.TaskLists.DeleteTaskList;

/// <summary>Endpoint 9, <c>DELETE /api/v1/task-lists/{listId}</c> (SPEC 4.5, 3.4).</summary>
public sealed class DeleteTaskListTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeleteList_OwnList_Returns204AndDeletesListAndItsTasks()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        await TaskListsApi.AddTasksAsync(factory, user.Id, inbox.Id, open: 1, completed: 0);

        using var response = await client.Http.DeleteListAsync(list.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Null(await TaskListsApi.FindListAsync(factory, list.Id));
        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, list.Id));
        Assert.Equal(1, await TaskListsApi.CountTasksAsync(factory, inbox.Id));
        using var get = await client.Http.GetListAsync(list.Id);
        await AuthApi.ReadProblemAsync(get, HttpStatusCode.NotFound);
    }

    // Each write happens right before the API deletes from that table, when it has not locked the rows involved yet.
    [Theory]
    [InlineData("Tasks", "DELETE TOP (1) FROM Tasks WHERE ListId = @listId", 2)]
    [InlineData(
        "TaskLists",
        "INSERT INTO Tasks (Id, UserId, ListId, Title, Priority, IsCompleted, CreatedAt, UpdatedAt) "
            + "SELECT NEWID(), UserId, Id, N'New', 2, 0, SYSUTCDATETIME(), SYSUTCDATETIME() "
            + "FROM TaskLists WHERE Id = @listId",
        4)]
    public async Task DeleteList_TasksChangedOnAnotherDeviceMeanwhile_Returns409AndDeletesNothing(
        string beforeDeleteFrom, string otherDeviceSql, int expectedTasks)
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom(beforeDeleteFrom));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        race.Sql = otherDeviceSql.Replace("@listId", $"'{list.Id}'", StringComparison.Ordinal);

        using var response = await client.Http.DeleteListAsync(list.Id);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal(AppDbContext.ConcurrentChangeMessage, problem.GetProperty("detail").GetString());
        Assert.Equal(1, race.Fired);
        Assert.NotNull(await TaskListsApi.FindListAsync(factory, list.Id));
        // Only the other device's own write is visible.
        Assert.Equal(expectedTasks, await TaskListsApi.CountTasksAsync(factory, list.Id));

        // Trying again (the user's decision) deletes the list and everything now in it.
        using var second = await client.Http.DeleteListAsync(list.Id);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, list.Id));
    }

    [Fact]
    public async Task DeleteList_ListDeletedOnAnotherDeviceMeanwhile_Returns409Then404()
    {
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, ConcurrentWriteInterceptor.DeletesFrom("Tasks"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        race.Sql = $"DELETE FROM Tasks WHERE ListId = '{list.Id}'; DELETE FROM TaskLists WHERE Id = '{list.Id}';";

        using var response = await client.Http.DeleteListAsync(list.Id);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal(1, race.Fired);
        using var second = await client.Http.DeleteListAsync(list.Id);
        await AuthApi.ReadProblemAsync(second, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteList_TaskStillReferencesList_LogsWarningNamingTheForeignKey()
    {
        // Looks the same as a bug that forgets to delete the tasks, which must be visible in the logs.
        var logs = new CapturingLoggerProvider();
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("TaskLists"));
        await using var raceHost = race.CreateHost(factory);
        await using var host = raceHost.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        using var client = host.CreateCookieClient(factory.Time);
        await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Very private name");
        race.Sql = $"""
            INSERT INTO Tasks (Id, UserId, ListId, Title, Priority, IsCompleted, CreatedAt, UpdatedAt)
            SELECT NEWID(), UserId, Id, N'Very private title', 2, 0, SYSUTCDATETIME(), SYSUTCDATETIME()
            FROM TaskLists WHERE Id = '{list.Id}';
            """;

        using var response = await client.Http.DeleteListAsync(list.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var entry = Assert.Single(logs.Entries, e => e.Category == typeof(ExceptionHandler).FullName);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("FK_Tasks_TaskLists_ListId", entry.Exception?.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(
            logs.Entries,
            e => $"{e.Message} {e.Exception}".Contains("Very private", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteList_Inbox_Returns409AndKeepsIt()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        await TaskListsApi.AddTasksAsync(factory, user.Id, inbox.Id, open: 1, completed: 0);

        using var response = await client.Http.DeleteListAsync(inbox.Id);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("The Inbox list cannot be deleted.", problem.GetProperty("detail").GetString());
        Assert.NotNull(await TaskListsApi.FindListAsync(factory, inbox.Id));
        Assert.Equal(1, await TaskListsApi.CountTasksAsync(factory, inbox.Id));
    }

    [Fact]
    public async Task DeleteList_UnknownId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.DeleteListAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteList_AnotherUsersList_Returns404AndListStillExists()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        var ownerUser = await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var secret = await owner.Http.CreateListOkAsync("Secret");
        await TaskListsApi.AddTasksAsync(factory, ownerUser.Id, secret.Id, open: 1, completed: 0);
        var ownerInbox = await owner.Http.GetInboxAsync();

        using var forList = await other.Http.DeleteListAsync(secret.Id);
        using var forInbox = await other.Http.DeleteListAsync(ownerInbox.Id);

        var problem = await AuthApi.ReadProblemAsync(forList, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
        await AuthApi.ReadProblemAsync(forInbox, HttpStatusCode.NotFound);
        Assert.NotNull(await TaskListsApi.FindListAsync(factory, secret.Id));
        Assert.Equal(1, await TaskListsApi.CountTasksAsync(factory, secret.Id));
        Assert.Contains(await owner.Http.GetListsOkAsync(), l => l.Id == secret.Id);
    }

    [Fact]
    public async Task DeleteList_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.DeleteListAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
