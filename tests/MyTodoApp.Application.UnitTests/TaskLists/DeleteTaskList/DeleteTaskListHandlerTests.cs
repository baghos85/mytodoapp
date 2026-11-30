using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.TaskLists.DeleteTaskList;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.TaskLists.DeleteTaskList;

public sealed class DeleteTaskListHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnList_DeletesListAndItsTasksOnly()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: true, Ct);
        var inboxTask = await _database.AddTaskAsync(userId, inbox.Id, completed: false, Ct);

        await HandleAsync(userId, list.Id);

        await using var fresh = _database.CreateContext();
        Assert.False(await fresh.TaskLists.AnyAsync(l => l.Id == list.Id, Ct));
        Assert.False(await fresh.Tasks.AnyAsync(t => t.ListId == list.Id, Ct));
        Assert.Equal([inboxTask.Id], await fresh.Tasks.Where(t => t.UserId == userId).Select(t => t.Id).ToListAsync(Ct));
        Assert.True(await fresh.TaskLists.AnyAsync(l => l.Id == inbox.Id, Ct));
    }

    [Fact]
    public async Task HandleAsync_Inbox_ThrowsConflictAndDeletesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, completed: false, Ct);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, inbox.Id));

        Assert.Equal("The Inbox list cannot be deleted.", exception.Message);
        await using var fresh = _database.CreateContext();
        Assert.True(await fresh.TaskLists.AnyAsync(l => l.Id == inbox.Id, Ct));
        Assert.Equal(1, await fresh.Tasks.CountAsync(t => t.ListId == inbox.Id, Ct));
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7()));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFoundAndKeepsIt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherId, "Secret", Ct);
        await _database.AddTaskAsync(otherId, otherList.Id, completed: false, Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, otherList.Id));

        await using var fresh = _database.CreateContext();
        Assert.True(await fresh.TaskLists.AnyAsync(l => l.Id == otherList.Id, Ct));
        Assert.Equal(1, await fresh.Tasks.CountAsync(t => t.ListId == otherList.Id, Ct));
    }

    private async Task HandleAsync(Guid userId, Guid listId)
    {
        await using var context = _database.CreateContext();
        var handler = new DeleteTaskListHandler(context, new FakeCurrentUser(userId));
        await handler.HandleAsync(new DeleteTaskListCommand(listId), Ct);
    }
}
