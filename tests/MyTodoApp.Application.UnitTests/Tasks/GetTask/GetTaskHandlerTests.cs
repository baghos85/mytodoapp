using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetTask;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.GetTask;

public sealed class GetTaskHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnTask_ReturnsDtoWithListName()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        var dueDate = new DateOnly(2026, 12, 1);
        var task = await _database.AddTaskAsync(
            userId, list.Id, Ct, title: "Report", notes: "Q4", dueDate: dueDate, priority: TaskPriority.Low);

        var dto = await HandleAsync(userId, task.Id);

        var now = _database.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(
            new TaskDto(task.Id, list.Id, "Work", "Report", "Q4", dueDate, TaskPriority.Low, false, null, now, now),
            dto);
        Assert.Equal(DateTimeKind.Utc, dto.CreatedAt.Kind);
    }

    [Fact]
    public async Task HandleAsync_CompletedTask_ReturnsCompletedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);

        var dto = await HandleAsync(userId, task.Id);

        Assert.True(dto.IsCompleted);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, dto.CompletedAt);
        Assert.Equal(DateTimeKind.Utc, dto.CompletedAt!.Value.Kind);
        Assert.Equal("Inbox", dto.ListName);
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7()));

        Assert.Equal("Task not found.", exception.Message);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTask_ThrowsTaskNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var otherTask = await _database.AddTaskAsync(otherId, otherInbox.Id, Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, otherTask.Id));
    }

    private async Task<TaskDto> HandleAsync(Guid userId, Guid taskId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetTaskHandler(context, new FakeCurrentUser(userId));
        return await handler.HandleAsync(new GetTaskQuery(taskId), Ct);
    }
}
