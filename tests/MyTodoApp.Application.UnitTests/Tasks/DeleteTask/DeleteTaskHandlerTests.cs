using MyTodoApp.Application.Tasks.DeleteTask;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.DeleteTask;

public sealed class DeleteTaskHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnTask_DeletesOnlyThatTask()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        var other = await _database.AddTaskAsync(userId, inbox.Id, Ct);

        await HandleAsync(userId, task.Id);

        Assert.Null(await _database.FindTaskAsync(task.Id, Ct));
        Assert.NotNull(await _database.FindTaskAsync(other.Id, Ct));
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTask_ThrowsTaskNotFoundAndKeepsIt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var otherTask = await _database.AddTaskAsync(otherId, otherInbox.Id, Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, otherTask.Id));

        Assert.NotNull(await _database.FindTaskAsync(otherTask.Id, Ct));
    }

    private async Task HandleAsync(Guid userId, Guid taskId)
    {
        await using var context = _database.CreateContext();
        var handler = new DeleteTaskHandler(context, new FakeCurrentUser(userId));
        await handler.HandleAsync(new DeleteTaskCommand(taskId), Ct);
    }
}
