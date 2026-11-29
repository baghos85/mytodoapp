using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.GetCompletedTasks;

/// <summary>Endpoint 19, <c>GET /api/v1/tasks/completed</c> (SPEC 4.7, 5.2, 5.4).</summary>
public sealed class GetCompletedTasksTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public GetCompletedTasksTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.Time.UtcNow = FixedTimeProvider.DefaultUtcNow;
    }

    [Fact]
    public async Task GetCompletedTasks_TasksInSeveralLists_Returns200MostRecentlyCompletedFirst()
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        var noDate = await client.Http.CreateTaskOkAsync(inbox.Id, "No date");
        var overdue = await client.Http.CreateTaskOkAsync(work.Id, "Overdue", dueDate: "2020-01-01");
        var future = await client.Http.CreateTaskOkAsync(inbox.Id, "Future", dueDate: "2099-12-31");
        await client.Http.CreateTaskOkAsync(work.Id, "Open", dueDate: "2026-11-27");
        (await client.Http.CompleteTaskAsync(overdue.Id)).Dispose();
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        (await client.Http.CompleteTaskAsync(future.Id)).Dispose();
        _factory.Time.Advance(TimeSpan.FromMinutes(1));
        (await client.Http.CompleteTaskAsync(noDate.Id)).Dispose();

        var result = await client.Http.GetCompletedTasksOkAsync();

        Assert.Equal([noDate.Id, future.Id, overdue.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["Inbox", "Inbox", "Work"], result.Items.Select(t => t.ListName));
        Assert.All(result.Items, t => Assert.True(t.IsCompleted));
        Assert.Equal(_factory.Time.UtcNow.UtcDateTime, result.Items[0].CompletedAt);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task GetCompletedTasks_MoreThan500_Returns500AndTruncated()
    {
        using var client = _factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        await TaskListsApi.AddTasksAsync(_factory, user.Id, inbox.Id, open: 1, completed: 501);

        var result = await client.Http.GetCompletedTasksOkAsync();

        Assert.Equal(500, result.Items.Count);
        Assert.All(result.Items, t => Assert.True(t.IsCompleted));
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task GetCompletedTasks_AnotherUsersTasks_AreNotVisible()
    {
        using var owner = _factory.CreateCookieClient();
        using var other = _factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(_factory);
        await other.RegisterAndLoginAsync(_factory);
        var secret = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");
        (await owner.Http.CompleteTaskAsync(secret.Id)).Dispose();
        var mine = await other.Http.CreateTaskOkAsync((await other.Http.GetInboxAsync()).Id, "Mine");
        (await other.Http.CompleteTaskAsync(mine.Id)).Dispose();

        var result = await other.Http.GetCompletedTasksOkAsync();

        Assert.Equal([mine.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task GetCompletedTasks_Anonymous_Returns401()
    {
        using var client = _factory.CreateCookieClient();

        using var response = await client.Http.GetCompletedTasksAsync();

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
