using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;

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
        Assert.Equal(0, inbox.CompletedTaskCount);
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
    public async Task HandleAsync_ListsWithTasks_CountsOnlyCompletedTasksPerList()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var openOnly = await _database.AddListAsync(userId, "Open only", Ct);
        await _database.AddListAsync(userId, "Empty", Ct);
        await _database.AddTaskAsync(userId, inbox.Id, completed: true, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: false, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: true, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: true, Ct);
        await _database.AddTaskAsync(userId, work.Id, completed: true, Ct);
        await _database.AddTaskAsync(userId, openOnly.Id, completed: false, Ct);

        var result = await HandleAsync(userId);

        var counts = result.Items.ToDictionary(l => l.Name, l => (l.OpenTaskCount, l.CompletedTaskCount));
        Assert.Equal(
            new Dictionary<string, (int, int)>
            {
                ["Inbox"] = (0, 1),
                ["Empty"] = (0, 0),
                ["Open only"] = (1, 0),
                ["Work"] = (1, 3),
            },
            counts);
    }

    [Fact]
    public async Task HandleAsync_CompletedTaskMovedToAnotherList_CountsItInTheNewList()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var work = await _database.AddListAsync(userId, "Work", Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, completed: true, Ct);
        await using (var context = _database.CreateContext())
        {
            context.Tasks.Attach(task);
            task.MoveTo(work.Id, _database.Time.GetUtcNow());
            await context.SaveChangesAsync(Ct);
        }

        var result = await HandleAsync(userId);

        var counts = result.Items.ToDictionary(l => l.Name, l => l.CompletedTaskCount);
        Assert.Equal(new Dictionary<string, int> { ["Inbox"] = 0, ["Work"] = 1 }, counts);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersLists_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherId, "Secret", Ct);
        await _database.AddTaskAsync(otherId, otherList.Id, completed: false, Ct);
        await _database.AddTaskAsync(otherId, otherList.Id, completed: true, Ct);
        var ownInbox = await _database.GetInboxAsync(userId, Ct);

        var result = await HandleAsync(userId);

        var only = Assert.Single(result.Items);
        Assert.Equal(ownInbox.Id, only.Id);
        Assert.Equal(0, only.OpenTaskCount);
        Assert.Equal(0, only.CompletedTaskCount);
    }

    private async Task<TaskListCollectionDto> HandleAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetTaskListsHandler(context, new FakeCurrentUser(userId));
        return await handler.HandleAsync(new GetTaskListsQuery(), Ct);
    }
}
