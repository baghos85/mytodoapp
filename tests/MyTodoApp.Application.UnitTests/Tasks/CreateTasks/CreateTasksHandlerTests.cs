using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CreateTasks;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Tasks.CreateTasks;

public sealed class CreateTasksHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnList_SavesAllInGivenOrderWithSharedDueDateAndPriority()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);
        var dueDate = new DateOnly(2026, 12, 24);
        string[] titles = ["Milk", " Bread ", "Apples", "Cheese"];

        var dtos = await HandleAsync(userId, new CreateTasksCommand(titles, list.Id, dueDate, TaskPriority.High));

        var now = _database.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(["Milk", "Bread", "Apples", "Cheese"], dtos.Select(d => d.Title));
        Assert.Equal(4, dtos.Select(d => d.Id).Distinct().Count());
        Assert.All(dtos, dto => Assert.Equal(
            new TaskDto(dto.Id, list.Id, "Groceries", dto.Title, null, dueDate, TaskPriority.High, false, null, now, now),
            dto));

        foreach (var dto in dtos)
        {
            var stored = await _database.FindTaskAsync(dto.Id, Ct);
            Assert.NotNull(stored);
            Assert.Equal(userId, stored.UserId);
            Assert.Equal(list.Id, stored.ListId);
            Assert.Equal(dto.Title, stored.Title);
            Assert.Null(stored.Notes);
            Assert.Equal(dueDate, stored.DueDate);
            Assert.Equal(TaskPriority.High, stored.Priority);
            Assert.False(stored.IsCompleted);
            // The batch sets no time or duration (SPEC 12.4 and 12.8, Q10).
            Assert.Null(stored.DueTime);
            Assert.Null(stored.DurationMinutes);
        }

        Assert.Equal(4, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_NoListGiven_SavesToInboxWithMediumPriorityAndNoDueDate()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(userId, "Work", Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var dtos = await HandleAsync(userId, new CreateTasksCommand(["One", "Two"]));

        Assert.Equal(["One", "Two"], dtos.Select(d => d.Title));
        Assert.All(dtos, dto =>
        {
            Assert.Equal(inbox.Id, dto.ListId);
            Assert.Equal("Inbox", dto.ListName);
            Assert.Equal(TaskPriority.Medium, dto.Priority);
            Assert.Null(dto.DueDate);
        });
        Assert.Equal(2, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_TwentyTitles_SavesAll()
    {
        var userId = await _database.AddUserAsync(Ct);
        var titles = Enumerable.Range(1, CreateTasksCommand.MaxTitles).Select(i => $"Task {i}").ToList();

        var dtos = await HandleAsync(userId, new CreateTasksCommand(titles));

        Assert.Equal(titles, dtos.Select(d => d.Title));
        Assert.Equal(20, await CountTasksAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public async Task HandleAsync_TitleCountOutOfRange_ThrowsValidationForTitlesAndSavesNothing(int count)
    {
        var userId = await _database.AddUserAsync(Ct);
        var titles = Enumerable.Range(1, count).Select(i => $"Task {i}").ToList();

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTasksCommand(titles)));

        Assert.Equal("titles", exception.Field);
        Assert.Equal("Give 1 to 20 titles.", exception.Message);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_NullTitles_ThrowsValidationForTitles()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTasksCommand(null!)));

        Assert.Equal("titles", exception.Field);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("")]
    public async Task HandleAsync_OneBlankTitle_ThrowsValidationNamingItAndSavesNothing(string invalid)
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTasksCommand(["Milk", "Bread", invalid, "Apples"])));

        Assert.Equal("titles", exception.Field);
        Assert.Equal("Title 3: The title must be between 1 and 200 characters.", exception.Message);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_LastTitleTooLong_ThrowsValidationNamingItAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        string[] titles = ["Milk", new string('a', TodoTask.TitleMaxLength + 1)];

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTasksCommand(titles)));

        Assert.Equal("titles", exception.Field);
        Assert.StartsWith("Title 2: ", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_DueDateOutOfRange_ThrowsValidationForDueDateAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTasksCommand(["Milk", "Bread"], DueDate: new DateOnly(2100, 1, 1))));

        Assert.Equal("dueDate", exception.Field);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_UndefinedPriority_ThrowsValidationForPriorityAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, new CreateTasksCommand(["Milk"], Priority: (TaskPriority)99)));

        Assert.Equal("priority", exception.Field);
        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_UnknownList_ThrowsTaskListNotFoundAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, new CreateTasksCommand(["Milk", "Bread"], Guid.CreateVersion7())));

        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFoundAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherId, "Groceries", Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(userId, new CreateTasksCommand(["Milk", "Bread"], otherList.Id)));

        Assert.Equal(0, await CountTasksAsync());
    }

    [Fact]
    public async Task HandleAsync_NoListGiven_UsesOwnInboxNotAnotherUsers()
    {
        var otherId = await _database.AddUserAsync(Ct);
        var userId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);

        var dtos = await HandleAsync(userId, new CreateTasksCommand(["Milk"]));

        var stored = await _database.FindTaskAsync(dtos[0].Id, Ct);
        Assert.NotNull(stored);
        Assert.Equal(userId, stored.UserId);
        Assert.NotEqual(otherInbox.Id, stored.ListId);
    }

    private async Task<IReadOnlyList<TaskDto>> HandleAsync(Guid userId, CreateTasksCommand command)
    {
        await using var context = _database.CreateContext();
        var handler = new CreateTasksHandler(context, new FakeCurrentUser(userId), _database.Time);
        return await handler.HandleAsync(command, Ct);
    }

    private async Task<int> CountTasksAsync()
    {
        await using var context = _database.CreateContext();
        return await context.Tasks.CountAsync(Ct);
    }
}
