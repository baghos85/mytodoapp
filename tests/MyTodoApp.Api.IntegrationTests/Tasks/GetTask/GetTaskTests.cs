using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.GetTask;

/// <summary>Endpoint 12, <c>GET /api/v1/tasks/{taskId}</c> (SPEC 4.6) and the <c>TaskDto</c> wire format (SPEC 3, 4.2).</summary>
public sealed class GetTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetTask_OwnTask_Returns200WithSpecJsonFormats()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");
        var created = await client.Http.CreateTaskOkAsync(list.Id, "Report", "Q4", "2026-12-24", "high");

        using var response = await client.Http.GetTaskAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await TasksApi.ReadJsonAsync(response);
        Assert.Equal(
            [
                "id", "listId", "listName", "title", "notes", "dueDate", "priority", "isCompleted", "completedAt", "createdAt",
                "updatedAt", "dueTime", "durationMinutes",
            ],
            json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("dueTime").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("durationMinutes").ValueKind);
        Assert.Equal(created.Id.ToString(), json.GetProperty("id").GetString());
        Assert.Equal(list.Id.ToString(), json.GetProperty("listId").GetString());
        Assert.Equal("Work", json.GetProperty("listName").GetString());
        Assert.Equal("2026-12-24", json.GetProperty("dueDate").GetString());
        Assert.Equal("high", json.GetProperty("priority").GetString());
        Assert.False(json.GetProperty("isCompleted").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("completedAt").ValueKind);
        var createdAt = json.GetProperty("createdAt").GetString()!;
        Assert.EndsWith("Z", createdAt);
        Assert.Equal(factory.Time.GetUtcNow().UtcDateTime, DateTime.Parse(createdAt, null, System.Globalization.DateTimeStyles.RoundtripKind));
        Assert.EndsWith("Z", json.GetProperty("updatedAt").GetString());
    }

    [Fact]
    public async Task GetTask_CompletedTask_ReturnsCompletedAtInUtc()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var created = await client.Http.CreateTaskOkAsync(inbox.Id);
        (await client.Http.CompleteTaskAsync(created.Id)).Dispose();

        using var response = await client.Http.GetTaskAsync(created.Id);

        var json = await TasksApi.ReadJsonAsync(response);
        Assert.True(json.GetProperty("isCompleted").GetBoolean());
        Assert.EndsWith("Z", json.GetProperty("completedAt").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("dueDate").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, json.GetProperty("notes").ValueKind);
    }

    [Fact]
    public async Task GetTask_UnknownId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetTaskAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Task not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetTask_NonGuidId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetAsync($"{TasksApi.Prefix}/not-a-guid", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetTask_AnotherUsersTask_Returns404()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");

        using var response = await other.Http.GetTaskAsync(task.Id);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Task not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetTask_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetTaskAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
