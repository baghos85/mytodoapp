using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.TaskLists.GetTaskList;

/// <summary>Endpoint 6, <c>GET /api/v1/task-lists/{listId}</c> (SPEC 4.5).</summary>
public sealed class GetTaskListTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetList_OwnList_Returns200WithDto()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var created = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, created.Id, open: 2, completed: 3);

        using var response = await client.Http.GetListAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<TaskListJson>(Ct);
        Assert.Equal(created with { OpenTaskCount = 2, CompletedTaskCount = 3 }, list);
    }

    [Fact]
    public async Task GetList_OwnList_ReturnsCountsUnderContractFieldNames()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var created = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, created.Id, open: 1, completed: 2);

        using var response = await client.Http.GetListAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(
            ["id", "name", "isDefault", "openTaskCount", "completedTaskCount", "createdAt", "updatedAt"],
            body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(1, body.RootElement.GetProperty("openTaskCount").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("completedTaskCount").GetInt32());
    }

    [Fact]
    public async Task GetList_AfterTaskChanges_CountsFollowCompleteUncompleteMoveAndDelete()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        var first = await client.Http.CreateTaskOkAsync(inbox.Id, "First");
        var second = await client.Http.CreateTaskOkAsync(inbox.Id, "Second");
        var third = await client.Http.CreateTaskOkAsync(inbox.Id, "Third");

        (await client.Http.CompleteTaskAsync(first.Id)).Dispose();
        (await client.Http.CompleteTaskAsync(second.Id)).Dispose();
        (await client.Http.CompleteTaskAsync(third.Id)).Dispose();
        Assert.Equal((0, 3), await CountsAsync(client, inbox.Id));

        (await client.Http.UncompleteTaskAsync(first.Id)).Dispose();
        Assert.Equal((1, 2), await CountsAsync(client, inbox.Id));

        var moved = await client.Http.GetTaskOkAsync(second.Id);
        using (var move = await client.Http.UpdateTaskAsync(second.Id, moved.ToUpdateBody() with { ListId = work.Id }))
        {
            Assert.Equal(HttpStatusCode.NoContent, move.StatusCode);
        }

        Assert.Equal((1, 1), await CountsAsync(client, inbox.Id));
        Assert.Equal((0, 1), await CountsAsync(client, work.Id));

        using (var delete = await client.Http.DeleteTaskAsync(third.Id))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        Assert.Equal((1, 0), await CountsAsync(client, inbox.Id));
    }

    [Fact]
    public async Task GetList_OtherUserHasCompletedTasks_TheyAreNotCounted()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        var otherUser = await other.RegisterAndLoginAsync(factory);
        var ownerList = await owner.Http.CreateListOkAsync("Work");
        var otherList = await other.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, otherUser.Id, otherList.Id, open: 1, completed: 4);

        Assert.Equal((0, 0), await CountsAsync(owner, ownerList.Id));
        Assert.Equal((0, 0), await CountsAsync(owner, (await owner.Http.GetInboxAsync()).Id));
        Assert.Equal((1, 4), await CountsAsync(other, otherList.Id));
    }

    [Fact]
    public async Task GetList_UnknownId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetListAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetList_NonGuidId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetAsync(TaskListsApi.Prefix + "/not-a-guid", Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetList_AnotherUsersList_Returns404IdenticalToUnknownId()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var secret = await owner.Http.CreateListOkAsync("Secret");
        var ownerInbox = await owner.Http.GetInboxAsync();

        using var forList = await other.Http.GetListAsync(secret.Id);
        using var forInbox = await other.Http.GetListAsync(ownerInbox.Id);
        using var forUnknown = await other.Http.GetListAsync(Guid.CreateVersion7());

        var expected = WithoutTraceId(await AuthApi.ReadProblemAsync(forUnknown, HttpStatusCode.NotFound));
        Assert.Equal(expected, WithoutTraceId(await AuthApi.ReadProblemAsync(forList, HttpStatusCode.NotFound)));
        Assert.Equal(expected, WithoutTraceId(await AuthApi.ReadProblemAsync(forInbox, HttpStatusCode.NotFound)));
    }

    [Fact]
    public async Task GetList_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetListAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    private static async Task<(int Open, int Completed)> CountsAsync(CookieClient client, Guid listId)
    {
        using var response = await client.Http.GetListAsync(listId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = (await response.Content.ReadFromJsonAsync<TaskListJson>(Ct))!;
        return (list.OpenTaskCount, list.CompletedTaskCount);
    }

    private static string WithoutTraceId(JsonElement problem) =>
        JsonSerializer.Serialize(problem.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .ToDictionary(p => p.Name, p => p.Value));
}
