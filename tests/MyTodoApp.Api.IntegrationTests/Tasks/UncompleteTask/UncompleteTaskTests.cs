using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.UncompleteTask;

/// <summary>Endpoint 16, <c>POST /api/v1/tasks/{taskId}/uncomplete</c> (SPEC 4.6).</summary>
public sealed class UncompleteTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UncompleteTask_CompletedTask_Returns204AndClearsCompletedAt()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id);
        (await client.Http.CompleteTaskAsync(task.Id)).Dispose();
        factory.Time.Advance(TimeSpan.FromMinutes(3));

        using var response = await client.Http.UncompleteTaskAsync(task.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        var reopened = await client.Http.GetTaskOkAsync(task.Id);
        Assert.False(reopened.IsCompleted);
        Assert.Null(reopened.CompletedAt);
        Assert.Equal(factory.Time.GetUtcNow().UtcDateTime, reopened.UpdatedAt);
        Assert.Equal([task.Id], (await client.Http.GetListTasksOkAsync(inbox.Id)).Items.Select(t => t.Id));
    }

    [Fact]
    public async Task UncompleteTask_OpenTask_Returns204AndChangesNothing()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTaskOkAsync((await client.Http.GetInboxAsync()).Id);
        factory.Time.Advance(TimeSpan.FromMinutes(3));

        using var response = await client.Http.UncompleteTaskAsync(task.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(task, await client.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task UncompleteTask_UnknownTask_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.UncompleteTaskAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Task not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task UncompleteTask_AnotherUsersTask_Returns404AndKeepsItCompleted()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");
        (await owner.Http.CompleteTaskAsync(task.Id)).Dispose();
        var completed = await owner.Http.GetTaskOkAsync(task.Id);

        using var response = await other.Http.UncompleteTaskAsync(task.Id);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal(completed, await owner.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task UncompleteTask_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.UncompleteTaskAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
