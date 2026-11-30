using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetCompletedTasks;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.GetCompletedTasks;

public sealed class GetCompletedTasksHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_MixedTasks_ReturnsCompletedTasksFromAllListsWithAnyDueDate()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var noDate = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var overdue = await _database.AddTaskAsync(userId, work.Id, Ct, dueDate: new DateOnly(2020, 1, 1), completed: true);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var future = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: new DateOnly(2099, 12, 31), completed: true);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Open");
        await _database.AddTaskAsync(userId, work.Id, Ct, title: "Open dated", dueDate: new DateOnly(2026, 11, 27));

        var result = await HandleAsync(userId);

        Assert.Equal([future.Id, overdue.Id, noDate.Id], result.Items.Select(t => t.Id));
        Assert.Equal(["Inbox", "Work", "Inbox"], result.Items.Select(t => t.ListName));
        Assert.All(result.Items, t => Assert.True(t.IsCompleted));
        Assert.All(result.Items, t => Assert.NotNull(t.CompletedAt));
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_SeveralTasks_SortedByCompletedAtDesc()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var first = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true, priority: TaskPriority.High);
        _database.Time.Advance(TimeSpan.FromMinutes(5));
        var tieA = await _database.AddTaskAsync(userId, work.Id, Ct, completed: true, dueDate: new DateOnly(2030, 1, 1));
        var tieB = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true, priority: TaskPriority.Low);
        _database.Time.Advance(TimeSpan.FromMinutes(5));
        var latest = await _database.AddTaskAsync(userId, work.Id, Ct, completed: true);

        var result = await HandleAsync(userId);

        Guid[] ids = [.. result.Items.Select(t => t.Id)];
        // Full ties: the id order differs between SQLite and SQL Server (SPEC 5.4), so only their position is asserted.
        Assert.Equivalent(new[] { tieA.Id, tieB.Id }, ids[1..3], strict: true);
        Assert.Equal([latest.Id, .. ids[1..3], first.Id], ids);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTasks_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var mine = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        await _database.AddTaskAsync(otherId, otherInbox.Id, Ct, completed: true);

        var result = await HandleAsync(userId);

        Assert.Equal([mine.Id], result.Items.Select(t => t.Id));
    }

    [Fact]
    public async Task HandleAsync_NoCompletedTasks_ReturnsEmptyNotTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct);

        var result = await HandleAsync(userId);

        Assert.Empty(result.Items);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_Exactly500Tasks_ReturnsAllNotTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed: true, Ct);

        var result = await HandleAsync(userId);

        Assert.Equal(500, result.Items.Count);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task HandleAsync_501Tasks_ReturnsMostRecent500AndTruncated()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddManyTasksAsync(userId, inbox.Id, 500, completed: true, Ct);
        _database.Time.Advance(TimeSpan.FromMinutes(1));
        var latest = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);

        var result = await HandleAsync(userId);

        Assert.Equal(500, result.Items.Count);
        Assert.True(result.Truncated);
        Assert.Equal(latest.Id, result.Items[0].Id);
    }

    private async Task<TaskCollectionDto> HandleAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetCompletedTasksHandler(context, new FakeCurrentUser(userId));
        return await handler.HandleAsync(new GetCompletedTasksQuery(), Ct);
    }
}
