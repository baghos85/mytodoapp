using MyTodoApp.Application.Tasks.UpdateTask;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.UpdateTask;

public sealed class UpdateTaskHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnTaskSameList_ReplacesFieldsAndUpdatedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Old", notes: "old notes");
        _database.Time.Advance(TimeSpan.FromHours(1));
        var dueDate = new DateOnly(2027, 3, 4);

        await HandleAsync(userId, new UpdateTaskCommand(task.Id, " New ", " new notes ", dueDate, TaskPriority.High, inbox.Id));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.NotNull(stored);
        Assert.Equal("New", stored.Title);
        Assert.Equal("new notes", stored.Notes);
        Assert.Equal(dueDate, stored.DueDate);
        Assert.Equal(TaskPriority.High, stored.Priority);
        Assert.Equal(inbox.Id, stored.ListId);
        Assert.Equal(task.CreatedAt, stored.CreatedAt);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, stored.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_NullNotesAndDueDate_ClearsThem()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, notes: "notes", dueDate: new DateOnly(2026, 12, 1));

        await HandleAsync(userId, new UpdateTaskCommand(task.Id, "Task", null, null, TaskPriority.Medium, inbox.Id));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Null(stored?.Notes);
        Assert.Null(stored?.DueDate);
    }

    [Fact]
    public async Task HandleAsync_OtherOwnList_MovesTaskAndKeepsOwner()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);

        await HandleAsync(userId, new UpdateTaskCommand(task.Id, "Task", null, null, TaskPriority.Medium, work.Id));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal(work.Id, stored?.ListId);
        Assert.Equal(userId, stored?.UserId);
    }

    [Fact]
    public async Task HandleAsync_CompletedTask_StaysCompletedWithSameCompletedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, completed: true);
        _database.Time.Advance(TimeSpan.FromHours(1));

        await HandleAsync(userId, new UpdateTaskCommand(task.Id, "Edited", null, null, TaskPriority.Low, inbox.Id));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.True(stored?.IsCompleted);
        Assert.Equal(task.CompletedAt, stored?.CompletedAt);
        Assert.Equal("Edited", stored?.Title);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTargetList_ThrowsTaskListNotFoundAndChangesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Mine");

        var exception = await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, new UpdateTaskCommand(task.Id, "Moved", null, null, TaskPriority.Medium, otherInbox.Id)));

        Assert.Equal("List not found.", exception.Message);
        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal(inbox.Id, stored?.ListId);
        Assert.Equal("Mine", stored?.Title);
    }

    [Fact]
    public async Task HandleAsync_UnknownTargetList_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, new UpdateTaskCommand(task.Id, "Task", null, null, TaskPriority.Medium, Guid.CreateVersion7())));
    }

    [Fact]
    public async Task HandleAsync_UnknownTask_ThrowsTaskNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(
            () => HandleAsync(userId, new UpdateTaskCommand(Guid.CreateVersion7(), "Task", null, null, TaskPriority.Medium, inbox.Id)));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTask_ThrowsTaskNotFoundAndChangesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);
        var otherTask = await _database.AddTaskAsync(otherId, otherInbox.Id, Ct, title: "Secret");

        await Assert.ThrowsAsync<TaskNotFoundException>(
            () => HandleAsync(userId, new UpdateTaskCommand(otherTask.Id, "Hacked", null, null, TaskPriority.High, inbox.Id)));

        var stored = await _database.FindTaskAsync(otherTask.Id, Ct);
        Assert.Equal("Secret", stored?.Title);
        Assert.Equal(otherInbox.Id, stored?.ListId);
    }

    [Fact]
    public async Task HandleAsync_BlankTitle_ThrowsValidationForTitleAndChangesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Keep");

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new UpdateTaskCommand(task.Id, " ", null, null, TaskPriority.Medium, inbox.Id)));

        Assert.Equal("title", exception.Field);
        Assert.Equal("Keep", (await _database.FindTaskAsync(task.Id, Ct))?.Title);
    }

    private async Task HandleAsync(Guid userId, UpdateTaskCommand command)
    {
        await using var context = _database.CreateContext();
        var handler = new UpdateTaskHandler(context, new FakeCurrentUser(userId), _database.Time);
        await handler.HandleAsync(command, Ct);
    }
}
