using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.CreateTaskList;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.TaskLists.CreateTaskList;

public sealed class CreateTaskListHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_ValidName_SavesListAndReturnsDto()
    {
        var userId = await _database.AddUserAsync(Ct);
        _database.Time.Advance(TimeSpan.FromMinutes(5));

        var result = await HandleAsync(userId, "Groceries");

        var now = _database.Time.GetUtcNow().UtcDateTime;
        Assert.Equal("Groceries", result.Name);
        Assert.False(result.IsDefault);
        Assert.Equal(0, result.OpenTaskCount);
        Assert.Equal(0, result.CompletedTaskCount);
        Assert.Equal(now, result.CreatedAt);
        Assert.Equal(now, result.UpdatedAt);
        Assert.Equal(7, result.Id.Version);

        await using var fresh = _database.CreateContext();
        var stored = await fresh.TaskLists.AsNoTracking().SingleAsync(l => l.Id == result.Id, Ct);
        Assert.Equal(userId, stored.UserId);
        Assert.Equal("Groceries", stored.Name);
        Assert.False(stored.IsDefault);
    }

    [Fact]
    public async Task HandleAsync_NameWithSurroundingWhitespace_StoresTrimmedName()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await HandleAsync(userId, "  Groceries \t");

        Assert.Equal("Groceries", result.Name);
        await using var fresh = _database.CreateContext();
        Assert.Equal("Groceries", (await fresh.TaskLists.SingleAsync(l => l.Id == result.Id, Ct)).Name);
    }

    [Theory]
    [InlineData("Work")]
    [InlineData("  Work  ")]
    [InlineData("Inbox")]
    public async Task HandleAsync_NameAlreadyUsed_ThrowsConflictAndSavesNothing(string name)
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(userId, "Work", Ct);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, name));

        Assert.Equal("A list with this name already exists.", exception.Message);
        Assert.Equal(2, await CountListsAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_NameUsedByAnotherUser_Succeeds()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(otherId, "Work", Ct);

        var result = await HandleAsync(userId, "Work");

        Assert.Equal("Work", result.Name);
        Assert.Equal(2, await CountListsAsync(userId));
        Assert.Equal(2, await CountListsAsync(otherId));
    }

    [Fact]
    public async Task HandleAsync_99ListsBesidesInbox_ThrowsLimitConflict()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddListsAsync(userId, TaskList.MaxListsPerUser - 1);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, "One too many"));

        Assert.Equal("You can have at most 100 lists.", exception.Message);
        Assert.Equal(100, await CountListsAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_98ListsBesidesInbox_CreatesThe100thList()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddListsAsync(userId, TaskList.MaxListsPerUser - 2);

        await HandleAsync(userId, "Last one");

        Assert.Equal(100, await CountListsAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_AnotherUserAtTheLimit_DoesNotCountTowardsMine()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        await AddListsAsync(otherId, TaskList.MaxListsPerUser - 1);

        var result = await HandleAsync(userId, "Mine");

        Assert.Equal("Mine", result.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task HandleAsync_BlankName_ThrowsValidationForName(string name)
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => HandleAsync(userId, name));

        Assert.Equal("name", exception.Field);
        Assert.Equal(1, await CountListsAsync(userId));
    }

    private async Task<TaskListDto> HandleAsync(Guid userId, string name)
    {
        await using var context = _database.CreateContext();
        var handler = new CreateTaskListHandler(context, new FakeCurrentUser(userId), _database.Time);
        return await handler.HandleAsync(new CreateTaskListCommand(name), Ct);
    }

    private async Task AddListsAsync(Guid userId, int count)
    {
        await using var context = _database.CreateContext();
        for (var i = 1; i <= count; i++)
        {
            context.TaskLists.Add(TaskList.Create(userId, $"List {i:D3}", _database.Time.GetUtcNow()));
        }

        await context.SaveChangesAsync(Ct);
    }

    private async Task<int> CountListsAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        return await context.TaskLists.CountAsync(l => l.UserId == userId, Ct);
    }
}
