using System.Globalization;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetUpcomingTasks;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.GetUpcomingTasks;

public sealed class GetUpcomingTasksHandlerTests : IDisposable
{
    // "Now" is FixedTimeProvider.DefaultUtcNow (2026-11-27 09:30 UTC), so today is 2026-11-27 in UTC and in Paris.
    private static readonly DateOnly Today = new(2026, 11, 27);

    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_MixedTasks_ReturnsOpenTasksDueAfterTodayFromAllListsWithNoHorizon()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var tomorrow = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(1));
        var farFuture = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: new DateOnly(2099, 12, 31));
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Today", dueDate: Today);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Overdue", dueDate: Today.AddDays(-1));
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "No due date");
        await _database.AddTaskAsync(userId, work.Id, Ct, title: "Done", dueDate: Today.AddDays(2), completed: true);

        var result = await HandleAsync(userId, "Europe/Paris");

        Assert.Equal([tomorrow.Id, farFuture.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["Inbox", "Work"], result.Items.Select(t => t.ListName));
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_SeveralTasks_SortedByDueDateThenPriorityDescThenCreatedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var dec1 = new DateOnly(2026, 12, 1);
        var dec1Low = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec1, priority: TaskPriority.Low);
        var dec1MediumFirst = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: dec1);
        var later = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2027, 6, 1), priority: TaskPriority.High);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var dec1MediumLater = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec1);
        var dec1High = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: dec1, priority: TaskPriority.High);
        var tieA = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(1));
        var tieB = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: Today.AddDays(1));

        var result = await HandleAsync(userId, "UTC");

        Guid[] ids = [.. result.Items.Select(t => t.Id)];
        // Full ties: the id order differs between SQLite and SQL Server (SPEC 5.4), so only their position is asserted.
        Assert.Equivalent(new[] { tieA.Id, tieB.Id }, ids[0..2], strict: true);
        Guid[] expected =
        [
            .. ids[0..2],
            dec1High.Id,
            dec1MediumFirst.Id,
            dec1MediumLater.Id,
            dec1Low.Id,
            later.Id,
        ];
        Assert.Equal(expected, ids);
    }

    // 2026-03-28 23:30 UTC is already 2026-03-29 00:30 in Paris (the night Paris switches to summer time).
    [Theory]
    [InlineData("Europe/Paris", false)]
    [InlineData("UTC", true)]
    public async Task HandleAsync_TaskDueOnTheNextUtcDay_UpcomingOnlyWhereThatDayHasNotStarted(string timeZone, bool included)
    {
        _database.Time.UtcNow = new DateTimeOffset(2026, 3, 28, 23, 30, 0, TimeSpan.Zero);
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var due29 = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 3, 29));
        var due30 = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 3, 30));

        var result = await HandleAsync(userId, timeZone);

        Guid[] expected = included ? [due29.Id, due30.Id] : [due30.Id];
        Assert.Equal(expected, result.Items.Select(t => t.Id));
    }

    // Paris enters summer time on 2026-03-29 at 01:00 UTC; the next local midnight is 22:00 UTC (UTC+2).
    [Theory]
    [InlineData("2026-03-29T21:59:59Z", true)]
    [InlineData("2026-03-29T22:00:00Z", false)]
    public async Task HandleAsync_AroundDstChange_DayStartsAtLocalMidnight(string utcNow, bool upcoming)
    {
        _database.Time.UtcNow = DateTimeOffset.Parse(utcNow, CultureInfo.InvariantCulture);
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 3, 30));

        var result = await HandleAsync(userId, "Europe/Paris");

        Assert.Equal(upcoming ? 1 : 0, result.Items.Count);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTasks_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var mine = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(1));
        await _database.AddTaskAsync(otherId, otherInbox.Id, Ct, dueDate: Today.AddDays(1));

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal([mine.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task HandleAsync_Exactly500Tasks_ReturnsAllNotTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed: false, Ct, dueDate: Today.AddDays(7));

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal(500, result.Items.Count);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_501Tasks_ReturnsFirst500InSortOrderAndTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed: false, Ct, dueDate: Today.AddDays(7));
        var tomorrow = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(1));

        var result = await HandleAsync(userId, "UTC");

        Assert.Equal(500, result.Items.Count);
        Assert.True(result.Truncated);
        Assert.Equal(tomorrow.Id, result.Items[0].Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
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
        var untimedHigh = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(3), priority: TaskPriority.High);
        var afternoonLow = await _database.AddTaskAsync(
            userId, inbox.Id, Ct, dueDate: Today.AddDays(3), priority: TaskPriority.Low, dueTime: new TimeOnly(14, 0));
        var untimedLow = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(3), priority: TaskPriority.Low);
        var morning = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(3), dueTime: new TimeOnly(9, 30), durationMinutes: 60);
        var midnight = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(3), dueTime: new TimeOnly(0, 0));
        var earlierDayLate = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today.AddDays(2), dueTime: new TimeOnly(23, 0));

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
        var handler = new GetUpcomingTasksHandler(context, new FakeCurrentUser(userId), _database.Time);
        return await handler.HandleAsync(new GetUpcomingTasksQuery(timeZone), Ct);
    }
}
