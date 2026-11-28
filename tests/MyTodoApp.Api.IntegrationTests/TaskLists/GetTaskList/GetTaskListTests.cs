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
        await TaskListsApi.AddTasksAsync(factory, user.Id, created.Id, open: 2, completed: 1);

        using var response = await client.Http.GetListAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<TaskListJson>(Ct);
        Assert.Equal(created with { OpenTaskCount = 2 }, list);
    }

    [Fact]
    public async Task GetList_UnknownId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetListAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("The list was not found.", problem.GetProperty("detail").GetString());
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

    private static string WithoutTraceId(JsonElement problem) =>
        JsonSerializer.Serialize(problem.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .ToDictionary(p => p.Name, p => p.Value));
}
