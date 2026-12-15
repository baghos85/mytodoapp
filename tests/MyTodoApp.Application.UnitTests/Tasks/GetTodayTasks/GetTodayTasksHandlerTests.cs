using System.Globalization;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetTodayTasks;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.GetTodayTasks;

public sealed class GetTodayTasksHandlerTests : IDisposable
{
    // "Now" is FixedTimeProvider.DefaultUtcNow (2026-11-27 09:30 UTC), so today is 2026-11-27 in UTC and in Paris.
    private static readonly DateOnly Today = new(2026, 11, 27);

    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_MixedTasks_ReturnsOpenTasksDueTodayOrOverdueFromAllLists()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var dueToday = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today);
        var overdue = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: Today.AddDays(-3));
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Tomorrow", dueDate: Today.AddDays(1));
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "No due date");
        await _database.AddTaskAsync(userId, work.Id, Ct, title: "Done today", dueDate: Today, completed: true);
        await _database.AddTaskAsync(userId, work.Id, Ct, title: "Done overdue", dueDate: Today.AddDays(-1), completed: true);

        var result = await HandleAsync(userId, "Europe/Paris");

        Assert.Equal([overdue.Id, dueToday.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["Work", "Inbox"], result.Items.Select(t => t.ListName));
        Assert.All(result.Items, t => Assert.False(t.IsCompleted));
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_SeveralTasks_SortedByDueDateThenPriorityDescThenCreatedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var todayLow = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today, priority: TaskPriority.Low);
        var todayMediumFirst = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: Today);
        var oldestOverdue = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2020, 1, 1), priority: TaskPriority.Low);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var todayMediumLater = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today);
        var todayHigh = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: Today, priority: TaskPriority.High);
        var yesterday = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(-1));
        var tieA = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(-2), priority: TaskPriority.High);
        var tieB = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: Today.AddDays(-2), priority: TaskPriority.High);

        var result = await HandleAsync(userId, "UTC");

        Guid[] ids = [.. result.Items.Select(t => t.Id)];
        // Full ties: the id order differs between SQLite and SQL Server (SPEC 5.4), so only their position is asserted.
        Assert.Equivalent(new[] { tieA.Id, tieB.Id }, ids[1..3], strict: true);
        Guid[] expected =
        [
            oldestOverdue.Id,
            .. ids[1..3],
            yesterday.Id,
            todayHigh.Id,
            todayMediumFirst.Id,
            todayMediumLater.Id,
            todayLow.Id,
        ];
        Assert.Equal(expected, ids);
    }

    // 2026-03-28 23:30 UTC is already 2026-03-29 00:30 in Paris (the night Paris switches to summer time).
    [Theory]
    [InlineData("Europe/Paris", true)]
    [InlineData("UTC", false)]
    public async Task HandleAsync_TaskDueOnTheNextUtcDay_IncludedOnlyWhereThatDayHasStarted(string timeZone, bool included)
    {
        _database.Time.UtcNow = new DateTimeOffset(2026, 3, 28, 23, 30, 0, TimeSpan.Zero);
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var due29 = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 3, 29));
        var due28 = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 3, 28));

        var result = await HandleAsync(userId, timeZone);

        Guid[] expected = included ? [due28.Id, due29.Id] : [due28.Id];
        Assert.Equal(expected, result.Items.Select(t => t.Id));
    }

    // Paris leaves summer time on 2026-10-25 at 01:00 UTC; the local midnight before that is 22:00 UTC (UTC+2).
    [Theory]
    [InlineData("2026-10-24T21:59:59Z", false)]
    [InlineData("2026-10-24T22:00:00Z", true)]
    public async Task HandleAsync_AroundDstChange_DayStartsAtLocalMidnight(string utcNow, bool included)
    {
        _database.Time.UtcNow = DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture);
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 10, 25));

        var result = await HandleAsync(userId, "Europe/Paris");

        Assert.Equal(included ? 1 : 0, result.Items.Count);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTasks_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var mine = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today);
        await _database.AddTaskAsync(otherId, otherInbox.Id, Ct, dueDate: Today);
        await _database.AddTaskAsync(otherId, otherInbox.Id, Ct, dueDate: Today.AddDays(-5));

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal([mine.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task HandleAsync_Exactly500Tasks_ReturnsAllNotTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed: false, Ct, dueDate: Today);

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal(500, result.Items.Count);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_501Tasks_ReturnsFirst500InSortOrderAndTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed: false, Ct, dueDate: Today);
        var overdue = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(-1));

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal(500, result.Items.Count);
        Assert.True(result.Truncated);
        Assert.Equal(overdue.Id, result.Items[0].Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Europe/Atlantis")]
    public async Task HandleAsync_MissingOrUnknownTimeZone_ThrowsValidationForTimeZone(string? timeZone)
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => HandleAsync(userId, timeZone));

        Assert.Equal("timeZone", exception.Field);
        Assert.Equal("The time zone is missing or unknown.", exception.Message);
    }

    [Fact]
    public async Task HandleAsync_TimedAndUntimedTasksOnOneDay_TimedFirstByTimeThenUntimedByPriority()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var untimedHigh = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today, priority: TaskPriority.High);
        var afternoonLow = await _database.AddTaskAsync(
            userId, inbox.Id, Ct, dueDate: Today, priority: TaskPriority.Low, dueTime: new TimeOnly(14, 0));
        var untimedLow = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today, priority: TaskPriority.Low);
        var morning = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today, dueTime: new TimeOnly(9, 30), durationMinutes: 60);
        var midnight = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today, dueTime: new TimeOnly(0, 0));
        var earlierDayLate = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(-1), dueTime: new TimeOnly(23, 0));

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal(
            [earlierDayLate.Id, midnight.Id, morning.Id, afternoonLow.Id, untimedHigh.Id, untimedLow.Id],
            result.Items.Select(t => t.Id));
        Assert.Equal(new TimeOnly(9, 30), result.Items[2].DueTime);
        Assert.Equal(60, result.Items[2].DurationMinutes);
    }

    private async Task<TaskCollectionDto> HandleAsync(Guid userId, string? timeZone)
    {
        await using var context = _database.CreateContext();
        var handler = new GetTodayTasksHandler(context, new FakeCurrentUser(userId), _database.Time);
        return await handler.HandleAsync(new GetTodayTasksQuery(timeZone), Ct);
    }
}
