using System.Net;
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

    [Fact]
    public async Task DeleteList_TaskDeletedOnAnotherDeviceAfterIdsWereRead_Returns204AndDeletesListAndTasks()
    {
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, ConcurrentWriteInterceptor.DeletesFrom("Tasks"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        race.Sql = $"DELETE TOP (1) FROM Tasks WHERE ListId = '{list.Id}'";

        using var response = await client.Http.DeleteListAsync(list.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, race.Fired);
        Assert.Null(await TaskListsApi.FindListAsync(factory, list.Id));
        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, list.Id));
    }

    [Fact]
    public async Task DeleteList_TaskDeletedOnAnotherDeviceOnEveryAttempt_Returns409AndDeletesNothing()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("Tasks"),
            everyTime: true);
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 4, completed: 1);
        race.Sql = $"DELETE TOP (1) FROM Tasks WHERE ListId = '{list.Id}'";

        using var response = await client.Http.DeleteListAsync(list.Id);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal(AppDbContext.ConcurrentChangeMessage, problem.GetProperty("detail").GetString());
        Assert.Equal(2, race.Fired);
        Assert.NotNull(await TaskListsApi.FindListAsync(factory, list.Id));
        // Only the other device's own two deletes are gone.
        Assert.Equal(5 - race.Fired, await TaskListsApi.CountTasksAsync(factory, list.Id));
    }

    [Fact]
    public async Task DeleteList_ListDeletedOnAnotherDeviceAfterItWasRead_RetriesAndReturns404()
    {
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, ConcurrentWriteInterceptor.DeletesFrom("Tasks"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        race.Sql = $"DELETE FROM Tasks WHERE ListId = '{list.Id}'; DELETE FROM TaskLists WHERE Id = '{list.Id}';";

        using var response = await client.Http.DeleteListAsync(list.Id);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
        Assert.Equal(1, race.Fired);
        Assert.Null(await TaskListsApi.FindListAsync(factory, list.Id));
    }

    [Fact]
    public async Task DeleteList_TaskAddedOnAnotherDeviceBeforeListDelete_RetriesAndReturns204()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("TaskLists"));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        race.Sql = InsertTaskSql(user.Id, list.Id);

        using var response = await client.Http.DeleteListAsync(list.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, race.Fired);
        Assert.Null(await TaskListsApi.FindListAsync(factory, list.Id));
        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, list.Id));
    }

    [Fact]
    public async Task DeleteList_TaskAddedOnAnotherDeviceOnEveryAttempt_Returns409AndDeletesNothing()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            ConcurrentWriteInterceptor.DeletesFrom("TaskLists"),
            everyTime: true);
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 2, completed: 1);
        race.Sql = InsertTaskSql(user.Id, list.Id);

        using var response = await client.Http.DeleteListAsync(list.Id);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal(AppDbContext.ConcurrentChangeMessage, problem.GetProperty("detail").GetString());
        Assert.Equal(2, race.Fired);
        Assert.NotNull(await TaskListsApi.FindListAsync(factory, list.Id));
        // The 3 original tasks were rolled back; the other device's 2 tasks are its own committed writes.
        Assert.Equal(3 + race.Fired, await TaskListsApi.CountTasksAsync(factory, list.Id));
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

    // Like adding a task on another device (POST /task-lists/{id}/tasks), committed on its own connection.
    private static string InsertTaskSql(Guid userId, Guid listId) => $"""
        INSERT INTO Tasks (Id, UserId, ListId, Title, Notes, DueDate, Priority, IsCompleted, CompletedAt, CreatedAt, UpdatedAt)
        VALUES (NEWID(), '{userId}', '{listId}', N'From another device', NULL, NULL, 2, 0, NULL, SYSUTCDATETIME(), SYSUTCDATETIME());
        """;
}
