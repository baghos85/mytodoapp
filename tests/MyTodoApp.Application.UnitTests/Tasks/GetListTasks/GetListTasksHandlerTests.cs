using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.GetListTasks;

public sealed class GetListTasksHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_NoStatus_ReturnsOnlyOpenTasksOfTheList()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var open = await _database.AddTaskAsync(userId, list.Id, Ct, title: "Open");
        await _database.AddTaskAsync(userId, list.Id, Ct, title: "Done", completed: true);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Other list");

        var result = await HandleAsync(userId, list.Id, status: null);

        var item = Assert.Single(result.Items);
        Assert.Equal(open.Id, item.Id);
        Assert.Equal("Work", item.ListName);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_StatusOpen_ReturnsOnlyOpenTasks()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var open = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);

        var result = await HandleAsync(userId, inbox.Id, "open");

        Assert.Equal([open.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task HandleAsync_StatusCompleted_ReturnsOnlyCompletedTasks()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct);
        var done = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);

        var result = await HandleAsync(userId, inbox.Id, "completed");

        var item = Assert.Single(result.Items);
        Assert.Equal(done.Id, item.Id);
        Assert.True(item.IsCompleted);
    }

    [Fact]
    public async Task HandleAsync_OpenTasks_SortedByDueDateNoDueDateLastThenPriorityDescThenCreatedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var dec1 = new DateOnly(2026, 12, 1);
        var dec5 = new DateOnly(2026, 12, 5);

        var noDateHigh = await _database.AddTaskAsync(userId, inbox.Id, Ct, priority: TaskPriority.High);
        var dec5Low = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec5, priority: TaskPriority.Low);
        var dec1MediumFirst = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec1);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var dec1MediumLater = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec1);
        var dec1High = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec1, priority: TaskPriority.High);
        var overdue = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2020, 1, 1), priority: TaskPriority.Low);
        var noDateLow = await _database.AddTaskAsync(userId, inbox.Id, Ct, priority: TaskPriority.Low);
        var tieA = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec5, priority: TaskPriority.High);
        var tieB = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: dec5, priority: TaskPriority.High);

        var result = await HandleAsync(userId, inbox.Id, "open");

        Guid[] ids = [.. result.Items.Select(t => t.Id)];
        // Full ties: the id order differs between SQLite and SQL Server (SPEC 5.4), so only their position is asserted.
        Assert.Equivalent(new[] { tieA.Id, tieB.Id }, ids[4..6], strict: true);
        Guid[] expected =
        [
            overdue.Id,
            dec1High.Id,
            dec1MediumFirst.Id,
            dec1MediumLater.Id,
            .. ids[4..6],
            dec5Low.Id,
            noDateHigh.Id,
            noDateLow.Id,
        ];
        Assert.Equal(expected, ids);
    }

    [Fact]
    public async Task HandleAsync_CompletedTasks_SortedByCompletedAtDesc()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var first = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        _database.Time.Advance(TimeSpan.FromMinutes(5));
        var tieA = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true, dueDate: new DateOnly(2030, 1, 1));
        var tieB = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true, priority: TaskPriority.High);
        _database.Time.Advance(TimeSpan.FromMinutes(5));
        var latest = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);

        var result = await HandleAsync(userId, inbox.Id, "completed");

        Guid[] ids = [.. result.Items.Select(t => t.Id)];
        // Full ties: the id order differs between SQLite and SQL Server (SPEC 5.4), so only their position is asserted.
        Assert.Equivalent(new[] { tieA.Id, tieB.Id }, ids[1..3], strict: true);
        Assert.Equal([latest.Id, .. ids[1..3], first.Id], ids);
    }

    [Fact]
    public async Task HandleAsync_StatusAll_ReturnsOpenTasksFirstThenCompletedTasks()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var doneEarlier = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2020, 1, 1), completed: true);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var doneLater = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        var openNoDate = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        var openDated = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2026, 12, 1));

        var result = await HandleAsync(userId, inbox.Id, "all");

        Assert.Equal([openDated.Id, openNoDate.Id, doneLater.Id, doneEarlier.Id], result.Items.Select(t => t.Id));
        Assert.False(result.Truncated);
    }

    [Theory]
    [InlineData("open", false)]
    [InlineData("completed", true)]
    public async Task HandleAsync_Exactly500Tasks_ReturnsAllNotTruncated(string status, bool completed)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed, Ct);

        var result = await HandleAsync(userId, inbox.Id, status);

        Assert.Equal(500, result.Items.Count);
        Assert.False(result.Truncated);
    }

    [Theory]
    [InlineData("open", false)]
    [InlineData("completed", true)]
    [InlineData("all", false)]
    [InlineData("all", true)]
    public async Task HandleAsync_501Tasks_Returns500AndTruncated(string status, bool completed)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 501, completed, Ct);

        var result = await HandleAsync(userId, inbox.Id, status);

        Assert.Equal(500, result.Items.Count);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_StatusAllOverTheCap_KeepsOpenTasksAndFillsUpWithMostRecentCompleted()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 499, completed: false, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var mostRecent = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);

        var result = await HandleAsync(userId, inbox.Id, "all");

        Assert.Equal(500, result.Items.Count);
        Assert.True(result.Truncated);
        Assert.All(result.Items.Take(499), t => Assert.False(t.IsCompleted));
        Assert.Equal(mostRecent.Id, result.Items[^1].Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Open")]
    [InlineData("done")]
    [InlineData("open,completed")]
    public async Task HandleAsync_InvalidStatus_ThrowsValidationForStatus(string status)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => HandleAsync(userId, inbox.Id, status));

        Assert.Equal("status", exception.Field);
        Assert.Equal("The status must be open, completed or all.", exception.Message);
    }

    [Fact]
    public async Task HandleAsync_UnknownList_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7(), null));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        await _database.AddTaskAsync(otherId, otherInbox.Id, Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, otherInbox.Id, "all"));
    }

    [Fact]
    public async Task HandleAsync_TimedAndUntimedTasksOnOneDay_TimedFirstByTimeThenUntimedThenNoDueDate()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var day = new DateOnly(2026, 12, 15);
        var untimedHigh = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: day, priority: TaskPriority.High);
        var afternoonLow = await _database.AddTaskAsync(
            userId, inbox.Id, Ct, dueDate: day, priority: TaskPriority.Low, dueTime: new TimeOnly(14, 0));
        var untimedLow = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: day, priority: TaskPriority.Low);
        var morning = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: day, dueTime: new TimeOnly(9, 30), durationMinutes: 60);
        var midnight = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: day, dueTime: new TimeOnly(0, 0));
        var earlierDayLate = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: day.AddDays(-1), dueTime: new TimeOnly(23, 0));
        var undated = await _database.AddTaskAsync(userId, inbox.Id, Ct, priority: TaskPriority.High);

        var result = await HandleAsync(userId, inbox.Id, null);

        Assert.Equal(
            [earlierDayLate.Id, midnight.Id, morning.Id, afternoonLow.Id, untimedHigh.Id, untimedLow.Id, undated.Id],
            result.Items.Select(t => t.Id));
        Assert.Equal(new TimeOnly(9, 30), result.Items[2].DueTime);
        Assert.Equal(60, result.Items[2].DurationMinutes);
    }

    private async Task<TaskCollectionDto> HandleAsync(Guid userId, Guid listId, string? status)
    {
        await using var context = _database.CreateContext();
        var handler = new GetListTasksHandler(context, new FakeCurrentUser(userId));
        return await handler.HandleAsync(new GetListTasksQuery(listId, status), Ct);
    }
}
