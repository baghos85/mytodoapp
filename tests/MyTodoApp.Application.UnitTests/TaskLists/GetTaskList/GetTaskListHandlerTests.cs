using MyTodoApp.Application.TaskLists.GetTaskList;
using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.TaskLists.GetTaskList;

public sealed class GetTaskListHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnList_ReturnsDtoWithOpenTaskCount()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, list.Id, completed: true, Ct);

        var result = await HandleAsync(userId, list.Id);

        Assert.Equal(
            new TaskListDto(list.Id, "Work", false, 1, list.CreatedAt, list.UpdatedAt),
            result);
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

        Assert.Equal("The list was not found.", exception.Message);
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
