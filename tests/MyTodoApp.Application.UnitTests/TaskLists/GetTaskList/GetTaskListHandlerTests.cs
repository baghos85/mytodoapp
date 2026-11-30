using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.GetTaskList;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.TaskLists.GetTaskList;

public sealed class GetTaskListHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnList_ReturnsDtoWithOpenAndCompletedTaskCounts()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: true, Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: true, Ct);

        var result = await HandleAsync(userId, list.Id);

        Assert.Equal(
            new TaskListDto(list.Id, "Work", false, 1, 2, list.CreatedAt, list.UpdatedAt),
            result);
    }

    [Fact]
    public async Task HandleAsync_ListWithoutTasks_ReturnsZeroCounts()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Empty", Ct);

        var result = await HandleAsync(userId, list.Id);

        Assert.Equal(0, result.OpenTaskCount);
        Assert.Equal(0, result.CompletedTaskCount);
    }

    [Fact]
    public async Task HandleAsync_TasksMovedInAndOut_CountsOnlyTasksCurrentlyInTheList()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var movedIn = await _database.AddTaskAsync(userId, inbox.Id, completed: true, Ct);
        var movedOut = await _database.AddTaskAsync(userId, work.Id, completed: true, Ct);
        await using (var context = _database.CreateContext())
        {
            context.Tasks.AttachRange(movedIn, movedOut);
            movedIn.MoveTo(work.Id, _database.Time.GetUtcNow());
            movedOut.MoveTo(inbox.Id, _database.Time.GetUtcNow());
            await context.SaveChangesAsync(Ct);
        }

        var result = await HandleAsync(userId, work.Id);

        Assert.Equal(0, result.OpenTaskCount);
        Assert.Equal(1, result.CompletedTaskCount);
    }

    [Fact]
    public async Task HandleAsync_AnotherUserHasTasks_TheyAreNotCounted()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        var otherList = await _database.AddListAsync(otherId, "Work", Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: true, Ct);
        await _database.AddTaskAsync(otherId, otherList.Id, completed: true, Ct);
        await _database.AddTaskAsync(otherId, otherList.Id, completed: false, Ct);

        var result = await HandleAsync(userId, list.Id);

        Assert.Equal(0, result.OpenTaskCount);
        Assert.Equal(1, result.CompletedTaskCount);
    }

    [Fact]
    public async Task HandleAsync_Inbox_ReturnsDefaultList()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var result = await HandleAsync(userId, inbox.Id);

        Assert.True(result.IsDefault);
        Assert.Equal("Inbox", result.Name);
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, Guid.CreateVersion7()));

        Assert.Equal("List not found.", exception.Message);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherId, "Secret", Ct);

        var exception = await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, otherList.Id));

        Assert.Equal(TaskListNotFoundException.DefaultMessage, exception.Message);
    }

    private async Task<TaskListDto> HandleAsync(Guid userId, Guid listId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetTaskListHandler(context, new FakeCurrentUser(userId));
        return await handler.HandleAsync(new GetTaskListQuery(listId), Ct);
    }
}
