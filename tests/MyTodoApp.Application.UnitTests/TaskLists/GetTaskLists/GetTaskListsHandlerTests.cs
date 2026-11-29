using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Application.UnitTests.Common;

namespace MyTodoApp.Application.UnitTests.TaskLists.GetTaskLists;

public sealed class GetTaskListsHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_NewUser_ReturnsOnlyTheInbox()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await HandleAsync(userId);

        var inbox = Assert.Single(result.Items);
        Assert.Equal("Inbox", inbox.Name);
        Assert.True(inbox.IsDefault);
        Assert.Equal(0, inbox.OpenTaskCount);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, inbox.CreatedAt);
        Assert.Equal(inbox.CreatedAt, inbox.UpdatedAt);
    }

    [Fact]
    public async Task HandleAsync_SeveralLists_SortsInboxFirstThenByName()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddListAsync(userId, "Groceries", Ct);
        await _database.AddListAsync(userId, "Admin", Ct);
        await _database.AddListAsync(userId, "Zoo", Ct);

        var result = await HandleAsync(userId);

        Assert.Equal(["Inbox", "Admin", "Groceries", "Work", "Zoo"], result.Items.Select(l => l.Name));
        Assert.Equal([true, false, false, false, false], result.Items.Select(l => l.IsDefault));
    }

    [Fact]
    public async Task HandleAsync_ListsWithTasks_CountsOnlyOpenTasksPerList()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        await _database.AddListAsync(userId, "Empty", Ct);
        await _database.AddTaskAsync(userId, inbox.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: true, Ct);

        var result = await HandleAsync(userId);

        var counts = result.Items.ToDictionary(l => l.Name, l => l.OpenTaskCount);
        Assert.Equal(new Dictionary<string, int> { ["Inbox"] = 1, ["Empty"] = 0, ["Work"] = 2 }, counts);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersLists_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherId, "Secret", Ct);
        await _database.AddTaskAsync(otherId, otherList.Id, completed: false, Ct);
        var ownInbox = await _database.GetInboxAsync(userId, Ct);

        var result = await HandleAsync(userId);

        var only = Assert.Single(result.Items);
        Assert.Equal(ownInbox.Id, only.Id);
        Assert.Equal(0, only.OpenTaskCount);
    }

    private async Task<TaskListCollectionDto> HandleAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetTaskListsHandler(context, new FakeCurrentUser(userId));
        return await handler.HandleAsync(new GetTaskListsQuery(), Ct);
    }
}
