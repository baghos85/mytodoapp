using MyTodoApp.Application.Tasks.UncompleteTask;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.UncompleteTask;

public sealed class UncompleteTaskHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_CompletedTask_ClearsCompletedAtAndSetsUpdatedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        _database.Time.Advance(TimeSpan.FromMinutes(30));

        await HandleAsync(userId, task.Id);

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.False(stored?.IsCompleted);
        Assert.Null(stored?.CompletedAt);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, stored?.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_OpenTask_ChangesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        _database.Time.Advance(TimeSpan.FromMinutes(30));

        await HandleAsync(userId, task.Id);

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.False(stored?.IsCompleted);
        Assert.Null(stored?.CompletedAt);
        Assert.Equal(task.UpdatedAt, stored?.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTask_ThrowsTaskNotFoundAndKeepsItCompleted()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var otherTask = await _database.AddTaskAsync(otherId, otherInbox.Id, Ct, completed: true);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, otherTask.Id));

        var stored = await _database.FindTaskAsync(otherTask.Id, Ct);
        Assert.True(stored?.IsCompleted);
        Assert.Equal(otherTask.CompletedAt, stored?.CompletedAt);
    }

    private async Task HandleAsync(Guid userId, Guid taskId)
    {
        await using var context = _database.CreateContext();
        var handler = new UncompleteTaskHandler(context, new FakeCurrentUser(userId), _database.Time);
        await handler.HandleAsync(new UncompleteTaskCommand(taskId), Ct);
    }
}
