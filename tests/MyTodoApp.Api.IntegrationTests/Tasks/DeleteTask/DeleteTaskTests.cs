using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.DeleteTask;

/// <summary>Endpoint 14, <c>DELETE /api/v1/tasks/{taskId}</c> (SPEC 4.6).</summary>
public sealed class DeleteTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeleteTask_OwnTask_Returns204AndTaskIsGone()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id);
        var kept = await client.Http.CreateTaskOkAsync(inbox.Id, "Kept");

        using var response = await client.Http.DeleteTaskAsync(task.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        using var get = await client.Http.GetTaskAsync(task.Id);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal([kept.Id], (await client.Http.GetListTasksOkAsync(inbox.Id, "all")).Items.Select(t => t.Id));
    }

    [Fact]
    public async Task DeleteTask_UnknownTask_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.DeleteTaskAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Task not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task DeleteTask_AnotherUsersTask_Returns404AndKeepsIt()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");

        using var response = await other.Http.DeleteTaskAsync(task.Id);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.NotNull(await TasksApi.FindTaskAsync(factory, task.Id));
    }

    [Fact]
    public async Task DeleteTask_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.DeleteTaskAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
