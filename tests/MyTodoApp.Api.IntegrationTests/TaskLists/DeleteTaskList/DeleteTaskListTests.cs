using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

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
        Assert.Equal("The list was not found.", problem.GetProperty("detail").GetString());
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
