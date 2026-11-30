using MyTodoApp.Application.Tasks.CompleteTask;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.CompleteTask;

public sealed class CompleteTaskHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OpenTask_SetsCompletedAtFromTimeProvider()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        _database.Time.Advance(TimeSpan.FromMinutes(30));

        await HandleAsync(userId, task.Id);

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        var now = _database.Time.GetUtcNow().UtcDateTime;
        Assert.True(stored?.IsCompleted);
        Assert.Equal(now, stored?.CompletedAt);
        Assert.Equal(DateTimeKind.Utc, stored?.CompletedAt?.Kind);
        Assert.Equal(now, stored?.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_AlreadyCompleted_KeepsOriginalCompletedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        await HandleAsync(userId, task.Id);
        var firstCompletedAt = _database.Time.GetUtcNow().UtcDateTime;
        _database.Time.Advance(TimeSpan.FromHours(2));

        await HandleAsync(userId, task.Id);

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.True(stored?.IsCompleted);
        Assert.Equal(firstCompletedAt, stored?.CompletedAt);
        Assert.Equal(firstCompletedAt, stored?.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTask_ThrowsTaskNotFoundAndKeepsItOpen()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var otherTask = await _database.AddTaskAsync(otherId, otherInbox.Id, Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, otherTask.Id));

        var stored = await _database.FindTaskAsync(otherTask.Id, Ct);
        Assert.False(stored?.IsCompleted);
        Assert.Null(stored?.CompletedAt);
    }

    private async Task HandleAsync(Guid userId, Guid taskId)
    {
        await using var context = _database.CreateContext();
        var handler = new CompleteTaskHandler(context, new FakeCurrentUser(userId), _database.Time);
        await handler.HandleAsync(new CompleteTaskCommand(taskId), Ct);
    }
}
