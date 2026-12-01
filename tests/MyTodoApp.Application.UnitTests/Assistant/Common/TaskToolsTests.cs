using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class TaskToolsTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task GetLists_UserHasLists_ReturnsThemInboxFirst()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(userId, "Groceries", Ct);

        var result = await GetListsAsync(userId);

        Assert.Equal(["Inbox", "Groceries"], result.Lists.Select(l => l.Name));
        Assert.Equal([true, false], result.Lists.Select(l => l.IsInbox));
    }

    [Fact]
    public async Task GetLists_AnotherUsersLists_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(otherUserId, "Secret", Ct);

        var result = await GetListsAsync(userId);

        var inbox = Assert.Single(result.Lists);
        Assert.Equal("Inbox", inbox.Name);
    }

    private async Task<ListsResult> GetListsAsync(Guid userId)
    {
        await using var services = new ServiceCollection()
            .AddApplication()
            .AddScoped<IAppDbContext>(_ => _database.CreateContext())
            .AddScoped<ICurrentUser>(_ => new FakeCurrentUser(userId))
            .BuildServiceProvider();
        await using var request = services.CreateAsyncScope();
        var tools = request.ServiceProvider.GetRequiredService<TaskTools>();

        return Assert.IsType<ListsResult>(await tools.GetListsAsync(Ct));
    }
}
