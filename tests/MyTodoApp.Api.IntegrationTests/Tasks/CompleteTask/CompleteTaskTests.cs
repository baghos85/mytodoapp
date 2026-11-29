using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.CompleteTask;

/// <summary>Endpoint 15, <c>POST /api/v1/tasks/{taskId}/complete</c> (SPEC 4.6).</summary>
public sealed class CompleteTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CompleteTask_OpenTask_Returns204AndSetsCompletedAtFromClock()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id);
        factory.Time.Advance(TimeSpan.FromMinutes(3));

        using var response = await client.Http.CompleteTaskAsync(task.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        var completed = await client.Http.GetTaskOkAsync(task.Id);
        var now = factory.Time.GetUtcNow().UtcDateTime;
        Assert.True(completed.IsCompleted);
        Assert.Equal(now, completed.CompletedAt);
        Assert.Equal(now, completed.UpdatedAt);
        Assert.Equal(0, (await client.Http.GetListsOkAsync()).Single(l => l.Id == inbox.Id).OpenTaskCount);
    }

    [Fact]
    public async Task CompleteTask_AlreadyCompleted_Returns204AndKeepsOriginalCompletedAt()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTaskOkAsync((await client.Http.GetInboxAsync()).Id);
        (await client.Http.CompleteTaskAsync(task.Id)).Dispose();
        var first = await client.Http.GetTaskOkAsync(task.Id);
        factory.Time.Advance(TimeSpan.FromHours(1));

        using var response = await client.Http.CompleteTaskAsync(task.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(first, await client.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task CompleteTask_UnknownTask_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CompleteTaskAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Task not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task CompleteTask_AnotherUsersTask_Returns404AndKeepsItOpen()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");

        using var response = await other.Http.CompleteTaskAsync(task.Id);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal(task, await owner.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task CompleteTask_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.CompleteTaskAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
