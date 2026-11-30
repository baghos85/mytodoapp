using System.Data.SqlTypes;
using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.GetListTasks;

/// <summary>Endpoint 10, <c>GET /api/v1/task-lists/{listId}/tasks?status=</c> (SPEC 4.6, 5.4).</summary>
public sealed class GetListTasksTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetListTasks_NoStatus_Returns200WithOpenTasksSortedPerSpec()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");
        var noDate = await client.Http.CreateTaskOkAsync(list.Id, "No date", priority: "high");
        var laterLow = await client.Http.CreateTaskOkAsync(list.Id, "Later low", dueDate: "2026-12-10", priority: "low");
        var soonMedium = await client.Http.CreateTaskOkAsync(list.Id, "Soon medium", dueDate: "2026-12-01");
        factory.Time.Advance(TimeSpan.FromSeconds(1));
        var soonMediumNewer = await client.Http.CreateTaskOkAsync(list.Id, "Soon medium newer", dueDate: "2026-12-01");
        var soonHigh = await client.Http.CreateTaskOkAsync(list.Id, "Soon high", dueDate: "2026-12-01", priority: "high");
        var overdue = await client.Http.CreateTaskOkAsync(list.Id, "Overdue", dueDate: "2020-01-01", priority: "low");
        var done = await client.Http.CreateTaskOkAsync(list.Id, "Done");
        (await client.Http.CompleteTaskAsync(done.Id)).Dispose();
        await client.Http.CreateTaskOkAsync((await client.Http.GetInboxAsync()).Id, "Other list");

        var result = await client.Http.GetListTasksOkAsync(list.Id);

        Assert.Equal(
            [overdue.Id, soonHigh.Id, soonMedium.Id, soonMediumNewer.Id, laterLow.Id, noDate.Id],
            result.Items.Select(t => t.Id));
        Assert.All(result.Items, t => Assert.Equal("Work", t.ListName));
        Assert.False(result.Truncated);
    }

    /// <summary>The final tie-breaker is SQL Server's <c>uniqueidentifier</c> order (SPEC 5.4); the clock is fixed.</summary>
    [Fact]
    public async Task GetListTasks_TasksTyingOnEveryOtherKey_SortedByIdInDatabaseOrder()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await client.Http.CreateTaskOkAsync(inbox.Id)).Id);
        }

        Guid[] expected = [.. ids.OrderBy(id => new SqlGuid(id))];

        var open = await client.Http.GetListTasksOkAsync(inbox.Id, "open");
        foreach (var id in ids)
        {
            (await client.Http.CompleteTaskAsync(id)).Dispose();
        }

        var completed = await client.Http.GetListTasksOkAsync(inbox.Id, "completed");

        Assert.Equal(expected, open.Items.Select(t => t.Id));
        Assert.Equal(expected, completed.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task GetListTasks_StatusCompletedAndAll_ReturnCompletedMostRecentFirstAfterOpen()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var open = await client.Http.CreateTaskOkAsync(inbox.Id, "Open");
        var doneFirst = await client.Http.CreateTaskOkAsync(inbox.Id, "Done first");
        var doneSecond = await client.Http.CreateTaskOkAsync(inbox.Id, "Done second");
        (await client.Http.CompleteTaskAsync(doneFirst.Id)).Dispose();
        factory.Time.Advance(TimeSpan.FromMinutes(1));
        (await client.Http.CompleteTaskAsync(doneSecond.Id)).Dispose();

        var completed = await client.Http.GetListTasksOkAsync(inbox.Id, "completed");
        var all = await client.Http.GetListTasksOkAsync(inbox.Id, "all");
        var openOnly = await client.Http.GetListTasksOkAsync(inbox.Id, "open");

        Assert.Equal([doneSecond.Id, doneFirst.Id], completed.Items.Select(t => t.Id));
        Assert.All(completed.Items, t => Assert.True(t.IsCompleted));
        Assert.Equal([open.Id, doneSecond.Id, doneFirst.Id], all.Items.Select(t => t.Id));
        Assert.Equal([open.Id], openOnly.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task GetListTasks_MoreThan500_Returns500AndTruncated()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        await TaskListsApi.AddTasksAsync(factory, user.Id, inbox.Id, open: 501, completed: 0);

        var result = await client.Http.GetListTasksOkAsync(inbox.Id);

        Assert.Equal(500, result.Items.Count);
        Assert.True(result.Truncated);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("OPEN")]
    [InlineData("")]
    public async Task GetListTasks_InvalidStatus_Returns400StatusError(string status)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.GetListTasksAsync(inbox.Id, status);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The status must be open, completed or all."], AuthApi.Errors(problem, "status"));
    }

    [Fact]
    public async Task GetListTasks_UnknownList_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetListTasksAsync(Guid.CreateVersion7());

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetListTasks_NonGuidListId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.GetAsync($"{TaskListsApi.Prefix}/not-a-guid/tasks", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetListTasks_AnotherUsersList_Returns404()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var ownerInbox = await owner.Http.GetInboxAsync();
        await owner.Http.CreateTaskOkAsync(ownerInbox.Id, "Secret");

        using var response = await other.Http.GetListTasksAsync(ownerInbox.Id, "all");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task GetListTasks_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetListTasksAsync(Guid.CreateVersion7());

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
