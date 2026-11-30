using System.Net;
using System.Text.Json;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.TaskLists.GetTaskLists;

/// <summary>Endpoint 5, <c>GET /api/v1/task-lists</c> (SPEC 4.5, 5.4).</summary>
public sealed class GetTaskListsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetLists_NewUser_Returns200WithInboxOnlyInContractShape()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetListsAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(["items"], body.RootElement.EnumerateObject().Select(p => p.Name));
        var inbox = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray().ToList());
        Assert.Equal(
            ["id", "name", "isDefault", "openTaskCount", "completedTaskCount", "createdAt", "updatedAt"],
            inbox.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Inbox", inbox.GetProperty("name").GetString());
        Assert.True(inbox.GetProperty("isDefault").GetBoolean());
        Assert.Equal(0, inbox.GetProperty("openTaskCount").GetInt32());
        Assert.Equal(0, inbox.GetProperty("completedTaskCount").GetInt32());
        Assert.EndsWith("Z", inbox.GetProperty("createdAt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetLists_SeveralLists_SortsInboxFirstThenByNameIgnoringCase()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        await client.Http.CreateListOkAsync("work");
        await client.Http.CreateListOkAsync("Groceries");
        await client.Http.CreateListOkAsync("admin");
        await client.Http.CreateListOkAsync("Zoo");

        var lists = await client.Http.GetListsOkAsync();

        Assert.Equal(["Inbox", "admin", "Groceries", "work", "Zoo"], lists.Select(l => l.Name));
    }

    [Fact]
    public async Task GetLists_ListsWithTasks_CountsOnlyOpenTasks()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        await TaskListsApi.AddTasksAsync(factory, user.Id, inbox.Id, open: 1, completed: 2);
        await TaskListsApi.AddTasksAsync(factory, user.Id, work.Id, open: 3, completed: 1);

        var lists = await client.Http.GetListsOkAsync();

        Assert.Equal([1, 3], lists.Select(l => l.OpenTaskCount));
    }

    [Fact]
    public async Task GetLists_ListsWithTasks_CountsCompletedTasksPerList()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        await client.Http.CreateListOkAsync("Zoo");
        await TaskListsApi.AddTasksAsync(factory, user.Id, inbox.Id, open: 1, completed: 2);
        await TaskListsApi.AddTasksAsync(factory, user.Id, work.Id, open: 3, completed: 1);

        using var response = await client.Http.GetListsAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var items = body.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([2, 1, 0], items.Select(i => i.GetProperty("completedTaskCount").GetInt32()));
        Assert.Equal([1, 3, 0], items.Select(i => i.GetProperty("openTaskCount").GetInt32()));
    }

    [Fact]
    public async Task GetLists_MoreThan500CompletedTasks_ReturnsExactCount()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        await TaskListsApi.AddTasksAsync(factory, user.Id, inbox.Id, open: 0, completed: 501);

        var lists = await client.Http.GetListsOkAsync();

        Assert.Equal(501, Assert.Single(lists).CompletedTaskCount);
    }

    [Fact]
    public async Task GetLists_TwoUsers_EachSeesOnlyTheirOwnLists()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        var firstUser = await first.RegisterAndLoginAsync(factory);
        await second.RegisterAndLoginAsync(factory);
        var secret = await first.Http.CreateListOkAsync("Secret plans");
        await TaskListsApi.AddTasksAsync(factory, firstUser.Id, secret.Id, open: 2, completed: 3);

        var secondLists = await second.Http.GetListsOkAsync();

        var inbox = Assert.Single(secondLists);
        Assert.True(inbox.IsDefault);
        Assert.Equal(0, inbox.OpenTaskCount);
        Assert.Equal(0, inbox.CompletedTaskCount);
        Assert.DoesNotContain(secondLists, l => l.Id == secret.Id);
        Assert.Equal(2, (await first.Http.GetListsOkAsync()).Count);
    }

    [Fact]
    public async Task GetLists_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetListsAsync();

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
