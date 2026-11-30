using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.TaskLists.RenameTaskList;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.TaskLists.RenameTaskList;

public sealed class RenameTaskListHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_OwnList_SavesTrimmedNameAndUpdatedAt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        _database.Time.Advance(TimeSpan.FromHours(1));

        await HandleAsync(userId, list.Id, "  Office  ");

        var stored = await FindAsync(list.Id);
        Assert.Equal("Office", stored.Name);
        Assert.Equal(list.CreatedAt, stored.CreatedAt);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, stored.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_SameNameInOtherCasing_Succeeds()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);

        await HandleAsync(userId, list.Id, "WORK");

        Assert.Equal("WORK", (await FindAsync(list.Id)).Name);
    }

    [Fact]
    public async Task HandleAsync_SameName_Succeeds()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);

        await HandleAsync(userId, list.Id, "Work");

        Assert.Equal("Work", (await FindAsync(list.Id)).Name);
    }

    [Theory]
    [InlineData("Groceries")]
    [InlineData(" Groceries ")]
    [InlineData("Inbox")]
    public async Task HandleAsync_NameUsedByAnotherOwnList_ThrowsConflictAndKeepsName(string name)
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddListAsync(userId, "Groceries", Ct);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, list.Id, name));

        Assert.Equal("A list with this name already exists.", exception.Message);
        Assert.Equal("Work", (await FindAsync(list.Id)).Name);
    }

    [Fact]
    public async Task HandleAsync_NameUsedByAnotherUsersList_Succeeds()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddListAsync(otherId, "Groceries", Ct);

        await HandleAsync(userId, list.Id, "Groceries");

        Assert.Equal("Groceries", (await FindAsync(list.Id)).Name);
    }

    [Theory]
    [InlineData("Renamed")]
    [InlineData("Inbox")]
    public async Task HandleAsync_Inbox_ThrowsConflictAndKeepsName(string name)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, inbox.Id, name));

        Assert.Equal("The Inbox list cannot be renamed.", exception.Message);
        Assert.Equal("Inbox", (await FindAsync(inbox.Id)).Name);
    }

    [Fact]
    public async Task HandleAsync_UnknownId_ThrowsTaskListNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, Guid.CreateVersion7(), "Work"));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFoundAndKeepsName()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherId, "Secret", Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, otherList.Id, "Mine now"));

        Assert.Equal("Secret", (await FindAsync(otherList.Id)).Name);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersInbox_ThrowsTaskListNotFoundNotInboxConflict()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherId, Ct);

        await Assert.ThrowsAsync<TaskListNotFoundException>(() => HandleAsync(userId, otherInbox.Id, "Renamed"));
    }

    [Fact]
    public async Task HandleAsync_BlankName_ThrowsValidationForName()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Work", Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => HandleAsync(userId, list.Id, "  "));

        Assert.Equal("name", exception.Field);
        Assert.Equal("Work", (await FindAsync(list.Id)).Name);
    }

    private async Task HandleAsync(Guid userId, Guid listId, string name)
    {
        await using var context = _database.CreateContext();
        var handler = new RenameTaskListHandler(context, new FakeCurrentUser(userId), _database.Time);
        await handler.HandleAsync(new RenameTaskListCommand(listId, name), Ct);
    }

    private async Task<TaskList> FindAsync(Guid listId)
    {
        await using var context = _database.CreateContext();
        return await context.TaskLists.AsNoTracking().SingleAsync(l => l.Id == listId, Ct);
    }
}
