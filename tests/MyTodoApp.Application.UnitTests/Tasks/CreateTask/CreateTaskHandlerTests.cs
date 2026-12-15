using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CreateTask;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.CreateTask;

public sealed class CreateTaskHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnList_SavesOpenTaskAndReturnsDto()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        var dueDate = new DateOnly(2026, 12, 24);

        var dto = await HandleAsync(userId, new CreateTaskCommand(list.Id, "  Buy milk ", " 2 litres ", dueDate, TaskPriority.High));

        var now = _database.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(7, dto.Id.Version);
        Assert.Equal(
            new TaskDto(dto.Id, list.Id, "Work", "Buy milk", "2 litres", dueDate, TaskPriority.High, false, null, now, now),
            dto);

        var stored = await _database.FindTaskAsync(dto.Id, Ct);
        Assert.NotNull(stored);
        Assert.Equal(userId, stored.UserId);
        Assert.Equal(list.Id, stored.ListId);
        Assert.Equal("Buy milk", stored.Title);
        Assert.Equal("2 litres", stored.Notes);
        Assert.Equal(dueDate, stored.DueDate);
        Assert.Equal(TaskPriority.High, stored.Priority);
        Assert.False(stored.IsCompleted);
        Assert.Null(stored.CompletedAt);
        Assert.Equal(now, stored.CreatedAt);
        Assert.Equal(now, stored.UpdatedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_BlankNotes_StoresNull(string? notes)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var dto = await HandleAsync(userId, new CreateTaskCommand(inbox.Id, "Task", notes, null, TaskPriority.Medium));

        Assert.Null(dto.Notes);
        Assert.Null(dto.DueDate);
        Assert.Equal("Inbox", dto.ListName);
        Assert.Null((await _database.FindTaskAsync(dto.Id, Ct))?.Notes);
    }

    [Fact]
    public async Task HandleAsync_UnknownList_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, new CreateTaskCommand(Guid.CreateVersion7(), "Task", null, null, TaskPriority.Medium)));

        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFoundAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, new CreateTaskCommand(otherInbox.Id, "Task", null, null, TaskPriority.Medium)));

        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_BlankTitle_ThrowsValidationForTitleAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTaskCommand(inbox.Id, "  ", null, null, TaskPriority.Medium)));

        Assert.Equal("title", exception.Field);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_DueDateOutOfRange_ThrowsValidationForDueDate()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTaskCommand(inbox.Id, "Task", null, new DateOnly(2100, 1, 1), TaskPriority.Medium)));

        Assert.Equal("dueDate", exception.Field);
    }

    [Fact]
    public async Task HandleAsync_TimeAndDuration_SavesAndReturnsThem()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var dueDate = new DateOnly(2026, 12, 24);

        var dto = await HandleAsync(
            userId, new CreateTaskCommand(inbox.Id, "Dentist", null, dueDate, TaskPriority.Medium, new TimeOnly(9, 30), 45));

        Assert.Equal(new TimeOnly(9, 30), dto.DueTime);
        Assert.Equal(45, dto.DurationMinutes);
        var stored = await _database.FindTaskAsync(dto.Id, Ct);
        Assert.Equal(new TimeOnly(9, 30), stored?.DueTime);
        Assert.Equal(45, stored?.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_NoTimeGiven_ReturnsNullTimeAndDuration()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var dto = await HandleAsync(userId, new CreateTaskCommand(inbox.Id, "Task", null, new DateOnly(2026, 12, 24), TaskPriority.Medium));

        Assert.Null(dto.DueTime);
        Assert.Null(dto.DurationMinutes);
    }

    [Fact]
    public async Task HandleAsync_TimeWithoutDueDate_ThrowsValidationForDueTimeAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTaskCommand(inbox.Id, "Task", null, null, TaskPriority.Medium, new TimeOnly(9, 30))));

        Assert.Equal("dueTime", exception.Field);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_DurationWithoutTime_ThrowsValidationForDurationAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTaskCommand(inbox.Id, "Task", null, new DateOnly(2026, 12, 24), TaskPriority.Medium, null, 30)));

        Assert.Equal("durationMinutes", exception.Field);
        Assert.Equal(0, await CountTasksAsync());
    }

    private async Task<TaskDto> HandleAsync(Guid userId, CreateTaskCommand command)
    {
        await using var context = _database.CreateContext();
        var handler = new CreateTaskHandler(context, new FakeCurrentUser(userId), _database.Time);
        return await handler.HandleAsync(command, Ct);
    }

    private async Task<int> CountTasksAsync()
    {
        await using var context = _database.CreateContext();
        return await context.Tasks.CountAsync(Ct);
    }
}
