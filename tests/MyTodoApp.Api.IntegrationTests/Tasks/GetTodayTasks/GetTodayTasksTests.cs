using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.GetTodayTasks;

/// <summary>Endpoint 17, <c>GET /api/v1/tasks/today?timeZone=</c> (SPEC 4.7, 5.1 to 5.4).</summary>
public sealed class GetTodayTasksTests : IClassFixture<ApiFactory>
{
    // 2026-03-28 23:30 UTC: already 2026-03-29 in Paris, still 2026-03-28 in UTC.
    private static readonly DateTimeOffset LateEveningUtc = new(2026, 3, 28, 23, 30, 0, TimeSpan.Zero);

    private readonly ApiFactory _factory;

    public GetTodayTasksTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.Time.UtcNow = LateEveningUtc;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetTodayTasks_EuropeParis_Returns200WithOpenTasksDueTodayAndOverdueSortedPerSpec()
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        var todayLow = await client.Http.CreateTaskOkAsync(inbox.Id, "Today low", dueDate: "2026-03-29", priority: "low");
        var todayHigh = await client.Http.CreateTaskOkAsync(work.Id, "Today high", dueDate: "2026-03-29", priority: "high");
        var overdue = await client.Http.CreateTaskOkAsync(work.Id, "Overdue", dueDate: "2026-03-20");
        await client.Http.CreateTaskOkAsync(inbox.Id, "Tomorrow", dueDate: "2026-03-30");
        await client.Http.CreateTaskOkAsync(inbox.Id, "No due date");
        var done = await client.Http.CreateTaskOkAsync(inbox.Id, "Done", dueDate: "2026-03-29");
        (await client.Http.CompleteTaskAsync(done.Id)).Dispose();

        var result = await client.Http.GetTodayTasksOkAsync("Europe/Paris");

        Assert.Equal([overdue.Id, todayHigh.Id, todayLow.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["Work", "Work", "Inbox"], result.Items.Select(t => t.ListName));
        Assert.Equal(["2026-03-20", "2026-03-29", "2026-03-29"], result.Items.Select(t => t.DueDate));
        Assert.False(result.Truncated);
    }

    /// <summary>Within a day timed tasks come first, by time (ADR-037); the view itself stays date-based.</summary>
    [Fact]
    public async Task GetTodayTasks_TimedAndUntimedTasks_TimedFirstByTimeWithTimesAsHourMinute()
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        var untimedHigh = await client.Http.CreateTaskOkAsync(inbox.Id, "Untimed high", dueDate: "2026-03-29", priority: "high");
        var evening = await client.Http.CreateTimedTaskOkAsync(inbox.Id, "Evening", "2026-03-29", "23:59", null);
        var early = await client.Http.CreateTimedTaskOkAsync(inbox.Id, "Early", "2026-03-29", "00:00", 30);
        var overdueLate = await client.Http.CreateTimedTaskOkAsync(inbox.Id, "Overdue late", "2026-03-28", "23:00");
        await client.Http.CreateTimedTaskOkAsync(inbox.Id, "Tomorrow early", "2026-03-30", "00:00");

        var result = await client.Http.GetTodayTasksOkAsync("Europe/Paris");

        Assert.Equal([overdueLate.Id, early.Id, evening.Id, untimedHigh.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["23:00", "00:00", "23:59", null], result.Items.Select(t => t.DueTime));
        Assert.Equal([60, 30, null, null], result.Items.Select(t => t.DurationMinutes));
    }

    [Fact]
    public async Task GetTodayTasks_SameInstantInUtc_DoesNotIncludeTheNextDay()
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);
        var inbox = await client.Http.GetInboxAsync();
        var due28 = await client.Http.CreateTaskOkAsync(inbox.Id, "Due 28", dueDate: "2026-03-28");
        await client.Http.CreateTaskOkAsync(inbox.Id, "Due 29", dueDate: "2026-03-29");

        var result = await client.Http.GetTodayTasksOkAsync("UTC");

        Assert.Equal([due28.Id], result.Items.Select(t => t.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Europe/Atlantis")]
    [InlineData("not a zone")]
    public async Task GetTodayTasks_MissingOrUnknownTimeZone_Returns400TimeZoneError(string? timeZone)
    {
        using var client = _factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(_factory);

        using var response = await client.Http.GetTodayTasksAsync(timeZone);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The time zone is missing or unknown."], AuthApi.Errors(problem, "timeZone"));
    }

    [Fact]
    public async Task GetTodayTasks_AnotherUsersTasks_AreNotVisible()
    {
        using var owner = _factory.CreateCookieClient();
        using var other = _factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(_factory);
        await other.RegisterAndLoginAsync(_factory);
        var ownerInbox = await owner.Http.GetInboxAsync();
        await owner.Http.CreateTaskOkAsync(ownerInbox.Id, "Secret today", dueDate: "2026-03-28");
        await owner.Http.CreateTaskOkAsync(ownerInbox.Id, "Secret overdue", dueDate: "2026-01-01");
        var mine = await other.Http.CreateTaskOkAsync((await other.Http.GetInboxAsync()).Id, "Mine", dueDate: "2026-03-28");

        var result = await other.Http.GetTodayTasksOkAsync("UTC");

        Assert.Equal([mine.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task GetTodayTasks_Anonymous_Returns401()
    {
        using var client = _factory.CreateCookieClient();

        using var response = await client.Http.GetAsync(TasksApi.ViewPath("today", "UTC"), Ct);

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
