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
    private static readonly DateOnly Day = new(2026, 12, 15);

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

    [Fact]
    public async Task HandleAsync_TimeAndDurationMissing_KeepsStoredValues()
    {
        var (userId, inboxId, task) = await AddTimedTaskAsync();
        var newDate = new DateOnly(2027, 1, 2);

        await HandleAsync(userId, new UpdateTaskCommand(task.Id, "Renamed", null, newDate, TaskPriority.High, inboxId));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal("Renamed", stored?.Title);
        Assert.Equal(newDate, stored?.DueDate);
        Assert.Equal(new TimeOnly(9, 30), stored?.DueTime);
        Assert.Equal(60, stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_NewTimeAndDuration_ReplacesThem()
    {
        var (userId, inboxId, task) = await AddTimedTaskAsync();

        await HandleAsync(userId, new UpdateTaskCommand(
            task.Id, "Task", null, Day, TaskPriority.Medium, inboxId, Optional<TimeOnly?>.Of(new TimeOnly(16, 45)), Optional<int?>.Of(90)));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal(new TimeOnly(16, 45), stored?.DueTime);
        Assert.Equal(90, stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_ExplicitNullDuration_ClearsOnlyTheDuration()
    {
        var (userId, inboxId, task) = await AddTimedTaskAsync();

        await HandleAsync(userId, new UpdateTaskCommand(
            task.Id, "Task", null, Day, TaskPriority.Medium, inboxId, DurationMinutes: Optional<int?>.Of(null)));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal(new TimeOnly(9, 30), stored?.DueTime);
        Assert.Null(stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_NullDueDateTimeAndDurationMissing_ClearsAllThree()
    {
        var (userId, inboxId, task) = await AddTimedTaskAsync();

        await HandleAsync(userId, new UpdateTaskCommand(task.Id, "Task", null, null, TaskPriority.Medium, inboxId));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Null(stored?.DueDate);
        Assert.Null(stored?.DueTime);
        Assert.Null(stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_NullTimeDurationMissing_ClearsTimeAndDuration()
    {
        var (userId, inboxId, task) = await AddTimedTaskAsync();

        await HandleAsync(userId, new UpdateTaskCommand(
            task.Id, "Task", null, Day, TaskPriority.Medium, inboxId, Optional<TimeOnly?>.Of(null)));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal(Day, stored?.DueDate);
        Assert.Null(stored?.DueTime);
        Assert.Null(stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_NullDueDateWithTimeGiven_ThrowsValidationForDueTimeAndChangesNothing()
    {
        var (userId, inboxId, task) = await AddTimedTaskAsync();

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => HandleAsync(userId, new UpdateTaskCommand(
            task.Id, "Changed", null, null, TaskPriority.Medium, inboxId, Optional<TimeOnly?>.Of(new TimeOnly(9, 30)))));

        Assert.Equal("dueTime", exception.Field);
        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal("Task", stored?.Title);
        Assert.Equal(Day, stored?.DueDate);
        Assert.Equal(new TimeOnly(9, 30), stored?.DueTime);
        Assert.Equal(60, stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTimedTask_ThrowsTaskNotFoundAndKeepsItsTime()
    {
        var (otherId, otherInboxId, otherTask) = await AddTimedTaskAsync();
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        await Assert.ThrowsAsync<TaskNotFoundException>(() => HandleAsync(userId, new UpdateTaskCommand(
            otherTask.Id, "Task", null, null, TaskPriority.Medium, inbox.Id, Optional<TimeOnly?>.Of(null), Optional<int?>.Of(null))));

        var stored = await _database.FindTaskAsync(otherTask.Id, Ct);
        Assert.Equal(new TimeOnly(9, 30), stored?.DueTime);
        Assert.Equal(60, stored?.DurationMinutes);
        Assert.Equal(otherInboxId, stored?.ListId);
        Assert.Equal(otherId, stored?.UserId);
    }

    /// <summary>A new user's task "Task" in their Inbox, due <see cref="Day"/> at 09:30 for 60 minutes.</summary>
    private async Task<(Guid UserId, Guid InboxId, TodoTask Task)> AddTimedTaskAsync()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(
            userId, inbox.Id, Ct, title: "Task", dueDate: Day, dueTime: new TimeOnly(9, 30), durationMinutes: 60);
        return (userId, inbox.Id, task);
    }

    private async Task HandleAsync(Guid userId, UpdateTaskCommand command)
    {
        await using var context = _database.CreateContext();
        var handler = new UpdateTaskHandler(context, new FakeCurrentUser(userId), _database.Time);
        await handler.HandleAsync(command, Ct);
    }
}
