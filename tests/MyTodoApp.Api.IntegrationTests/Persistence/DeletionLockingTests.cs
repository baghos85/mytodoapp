using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Persistence;

/// <summary>
/// Account and list deletion lock only the deleted rows (#70, ADR-029): no key-range locks (which SQL Server takes
/// for <c>ON DELETE CASCADE</c>) and no waiting on other users' locked rows (which a scanning <c>DELETE</c> does).
/// </summary>
public sealed class DeletionLockingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // Generous for a slow CI runner; a blocked delete waits until the other transaction ends (30 s command timeout).
    private static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(10);

    // Several chunks and almost the whole table: the case where a scan is most attractive.
    private const int ManyTasks = 1_200;

    // More rows than SQL Server's lock escalation threshold (5,000 locks on one index).
    private const int EscalationTasks = 6_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(5)]
    [InlineData(EscalationTasks)]
    public async Task DeleteMe_UserWithListsAndTasks_HoldsOnlyRowLocksNoKeyRangeLocks(int taskCount)
    {
        var locks = new KeyLockSnapshotInterceptor();
        await using var host = CreateHost(locks);
        await AddOtherUserWithTasksAsync(host);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Mine");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: taskCount - 2, completed: 2);
        locks.Clear();

        using var response = await client.Http.DeleteMeWithPasswordAsync(user.Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertOnlyRowLocks(locks.Locks, expectedTaskRows: taskCount);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(EscalationTasks)]
    public async Task DeleteList_ListWithTasks_HoldsOnlyRowLocksNoKeyRangeLocks(int taskCount)
    {
        var locks = new KeyLockSnapshotInterceptor();
        await using var host = CreateHost(locks);
        await AddOtherUserWithTasksAsync(host);
        using var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Mine");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: taskCount - 2, completed: 2);
        locks.Clear();

        using var response = await client.Http.DeleteListAsync(list.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertOnlyRowLocks(locks.Locks, expectedTaskRows: taskCount);
        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, list.Id));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(ManyTasks)]
    public async Task DeleteMe_WhileAnotherUserHoldsWriteLocksOnTheirData_CompletesWithoutWaiting(int taskCount)
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Mine");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: taskCount - 2, completed: 2);
        var otherUserId = await AddOtherUserWithTasksAsync(factory);

        await using (var otherWrites = await LockAllRowsOfAsync(otherUserId))
        {
            var delete = client.Http.DeleteMeWithPasswordAsync(user.Password);
            var finished = await Task.WhenAny(delete, Task.Delay(MaxDuration, Ct)) == delete;

            Assert.True(finished, "DELETE /auth/me waited for another user's row locks.");
            using var response = await delete;
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.Users.AnyAsync(u => u.Id == user.Id, Ct));
        Assert.True(await context.Tasks.AnyAsync(t => t.UserId == otherUserId, Ct));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(ManyTasks)]
    public async Task DeleteList_WhileAnotherUserHoldsWriteLocksOnTheirData_CompletesWithoutWaiting(int taskCount)
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Mine");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: taskCount - 2, completed: 2);
        var otherUserId = await AddOtherUserWithTasksAsync(factory);

        await using (var otherWrites = await LockAllRowsOfAsync(otherUserId))
        {
            var delete = client.Http.DeleteListAsync(list.Id);
            var finished = await Task.WhenAny(delete, Task.Delay(MaxDuration, Ct)) == delete;

            Assert.True(finished, "DELETE /task-lists/{id} waited for another user's row locks.");
            using var response = await delete;
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(0, await TaskListsApi.CountTasksAsync(factory, list.Id));
    }

    private static void AssertOnlyRowLocks(IReadOnlyList<KeyLockSnapshotInterceptor.KeyLock> locks, int expectedTaskRows)
    {
        Assert.DoesNotContain(locks, l => l.Mode.StartsWith("Range", StringComparison.Ordinal));
        // Proves the snapshot saw the delete: one exclusive key lock per deleted task row (so no lock escalation).
        Assert.Equal(expectedTaskRows, locks.Count(l => l is { Mode: "X", Table: "Tasks", Index: "PK_Tasks" }));
    }

    private WebApplicationFactory<Program> CreateHost(KeyLockSnapshotInterceptor locks) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(locks))));

    // Another user with an extra list and tasks, so the deleted rows have neighbours in every index.
    private async Task<Guid> AddOtherUserWithTasksAsync(WebApplicationFactory<Program> host)
    {
        using var other = host.CreateCookieClient(factory.Time);
        var otherUser = await other.RegisterAndLoginAsync(host);
        var otherList = await other.Http.CreateListOkAsync("Theirs");
        await TaskListsApi.AddTasksAsync(factory, otherUser.Id, otherList.Id, open: 3, completed: 2);
        var inbox = await other.Http.GetInboxAsync();
        await TaskListsApi.AddTasksAsync(factory, otherUser.Id, inbox.Id, open: 2, completed: 0);
        return otherUser.Id;
    }

    /// <summary>
    /// An open transaction that has updated all of <paramref name="userId"/>'s lists and tasks, so it holds
    /// exclusive locks on them until disposed (rolled back), like another user's write in progress.
    /// </summary>
    private async Task<SqlConnection> LockAllRowsOfAsync(Guid userId)
    {
        var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Ct);
        var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE TaskLists SET UpdatedAt = DATEADD(millisecond, 1, UpdatedAt) WHERE UserId = @userId;
            UPDATE Tasks SET UpdatedAt = DATEADD(millisecond, 1, UpdatedAt) WHERE UserId = @userId;
            """;
        command.Parameters.AddWithValue("@userId", userId);
        await command.ExecuteNonQueryAsync(Ct);
        return connection;
    }
}
