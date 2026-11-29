using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.GetUpcomingTasks;

/// <summary>Endpoint 18, <c>GET /api/v1/tasks/upcoming?timeZone=</c> (SPEC 4.7, 5.1 to 5.4).</summary>
public sealed class GetUpcomingTasksTests : IClassFixture<ApiFactory>
{
    // 2026-03-28 23:30 UTC: already 2026-03-29 in Paris, still 2026-03-28 in UTC.
    private static readonly DateTimeOffset LateEveningUtc = new(2026, 3, 28, 23, 30, 0, TimeSpan.Zero);

    private readonly ApiFactory _factory;

    public GetUpcomingTasksTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.Time.UtcNow = LateEveningUtc;
    }

    [Fact]
    public async Task GetUpcomingTasks_EuropeParis_Returns200WithOpenTasksDueAfterTodaySortedPerSpec()
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        var farFuture = await client.Http.CreateTaskOkAsync(work.Id, "Far future", dueDate: "2099-12-31", priority: "high");
        var tomorrowLow = await client.Http.CreateTaskOkAsync(inbox.Id, "Tomorrow low", dueDate: "2026-03-30", priority: "low");
        var tomorrowHigh = await client.Http.CreateTaskOkAsync(work.Id, "Tomorrow high", dueDate: "2026-03-30", priority: "high");
        await client.Http.CreateTaskOkAsync(inbox.Id, "Today in Paris", dueDate: "2026-03-29");
        await client.Http.CreateTaskOkAsync(inbox.Id, "Overdue", dueDate: "2026-03-01");
        await client.Http.CreateTaskOkAsync(inbox.Id, "No due date");
        var done = await client.Http.CreateTaskOkAsync(inbox.Id, "Done", dueDate: "2026-04-01");
        (await client.Http.CompleteTaskAsync(done.Id)).Dispose();

        var result = await client.Http.GetUpcomingTasksOkAsync("Europe/Paris");

        Assert.Equal([tomorrowHigh.Id, tomorrowLow.Id, farFuture.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["Work", "Inbox", "Work"], result.Items.Select(t => t.ListName));
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task GetUpcomingTasks_SameInstantInUtc_IncludesTheNextDay()
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        await client.Http.CreateTaskOkAsync(inbox.Id, "Due 28", dueDate: "2026-03-28");
        var due29 = await client.Http.CreateTaskOkAsync(inbox.Id, "Due 29", dueDate: "2026-03-29");

        var result = await client.Http.GetUpcomingTasksOkAsync("UTC");

        Assert.Equal([due29.Id], result.Items.Select(t => t.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Europe/Atlantis")]
    public async Task GetUpcomingTasks_MissingOrUnknownTimeZone_Returns400TimeZoneError(string? timeZone)
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);

        using var response = await client.Http.GetUpcomingTasksAsync(timeZone);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The time zone is missing or unknown."], AuthApi.Errors(problem, "timeZone"));
    }

    [Fact]
    public async Task GetUpcomingTasks_AnotherUsersTasks_AreNotVisible()
    {
        using var owner = _factory.CreateCookieClient();
        using var other = _factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(_factory);
        await other.RegisterAndLoginAsync(_factory);
        var ownerInbox = await owner.Http.GetInboxAsync();
        await owner.Http.CreateTaskOkAsync(ownerInbox.Id, "Secret", dueDate: "2026-04-01");
        var mine = await other.Http.CreateTaskOkAsync((await other.Http.GetInboxAsync()).Id, "Mine", dueDate: "2026-04-02");

        var result = await other.Http.GetUpcomingTasksOkAsync("Europe/Paris");

        Assert.Equal([mine.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task GetUpcomingTasks_Anonymous_Returns401()
    {
        using var client = _factory.CreateCookieClient();

        using var response = await client.Http.GetUpcomingTasksAsync("UTC");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
