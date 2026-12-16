using System.Data.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CreateTasks;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Tasks.CreateTasks;

/// <summary>
/// CreateTasks (no endpoint; the assistant's batch create) on real SQL Server through the real registrations: all
/// tasks or none are saved, also when the list is deleted on another device before the insert or the last of several
/// INSERT commands fails (a 409 with the earlier ones rolled back), and other users' lists are not visible.
/// </summary>
public sealed class CreateTasksSqlServerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HandleAsync_TwentyTitlesToInbox_SavesAllInOrder()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);
        var titles = Enumerable.Range(1, CreateTasksCommand.MaxTitles).Select(i => $"Task {i}").ToList();

        var created = await HandleAsync(host, new CreateTasksCommand(titles));

        Assert.Equal(titles, created.Select(t => t.Title));
        Assert.All(created, t => Assert.Equal(TaskList.InboxName, t.ListName));
        var stored = await StoredTitlesAsync(userId);
        Assert.Equal(titles.Order(StringComparer.Ordinal), stored.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task HandleAsync_ListDeletedOnAnotherDeviceBeforeTheInsert_ThrowsConflictAndSavesNothing()
    {
        var userId = await AddUserAsync();
        var listId = await AddListAsync(userId, "Groceries");
        var race = new ConcurrentWriteInterceptor(factory.ConnectionString, InsertsTasks)
        {
            Sql = DeleteListSql(listId),
        };
        await using var host = CreateHost(userId, race);

        await Assert.ThrowsAsync<ConflictException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", "Bread", "Apples"], listId)));

        Assert.Equal(1, race.Fired);
        Assert.Empty(await StoredTitlesAsync(userId));
        Assert.False(await ListExistsAsync(listId));
    }

    // One INSERT command per task, so the earlier tasks are already in the database when the last INSERT fails. EF's
    // own SaveChanges transaction would roll them back too; the explicit ExecuteInTransactionAsync transaction is what
    // makes the failure a 409 instead of a 404, so this test fails if either is removed. A list delete on another
    // device cannot cause this failure (its foreign key check waits for the locks on the rows inserted so far), so the
    // last INSERT points to a list that does not exist.
    [Fact]
    public async Task HandleAsync_OneInsertPerTaskAndTheLastIsRejected_RollsBackTheEarlierInserts()
    {
        var userId = await AddUserAsync();
        var listId = await AddListAsync(userId, "Groceries");
        var rejectLast = new RejectInsertNumber(3, listId);
        await using var host = CreateHost(userId, rejectLast, maxBatchSize: 1);

        await Assert.ThrowsAsync<ConflictException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", "Bread", "Apples"], listId)));

        Assert.Equal(3, rejectLast.Inserts);
        Assert.Empty(await StoredTitlesAsync(userId));
        Assert.True(await ListExistsAsync(listId));
    }

    [Fact]
    public async Task HandleAsync_OneInvalidTitle_SavesNothing()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", " ", "Apples"])));

        Assert.Equal("titles", exception.Field);
        Assert.Empty(await StoredTitlesAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFoundAndSavesNothing()
    {
        var userId = await AddUserAsync();
        var otherId = await AddUserAsync();
        var otherInboxId = await InboxIdAsync(otherId);
        await using var host = CreateHost(userId);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", "Bread"], otherInboxId)));

        Assert.Empty(await StoredTitlesAsync(userId));
        Assert.Empty(await StoredTitlesAsync(otherId));
    }

    private static async Task<IReadOnlyList<TaskDto>> HandleAsync(
        WebApplicationFactory<Program> host, CreateTasksCommand command)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<ICommandHandler<CreateTasksCommand, IReadOnlyList<TaskDto>>>();
        return await handler.HandleAsync(command, Ct);
    }

    // The app on the same database, with the user signed in and optionally an interceptor on its database commands.
    private WebApplicationFactory<Program> CreateHost(
        Guid userId, IInterceptor? interceptor = null, int? maxBatchSize = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICurrentUser>();
            services.AddScoped<ICurrentUser>(_ => new SignedIn(userId));
            if (interceptor is not null)
            {
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor));
            }

            if (maxBatchSize is { } size)
            {
                services.ConfigureDbContext<AppDbContext>(options => options.UseSqlServer(sql => sql.MaxBatchSize(size)));
            }
        }));

    private static bool InsertsTasks(string sql) => sql.StartsWith("INSERT INTO [Tasks]", StringComparison.Ordinal);

    private static string DeleteListSql(Guid listId) => $"DELETE FROM TaskLists WHERE Id = '{listId}'";

    private async Task<Guid> AddUserAsync()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var user = new User
        {
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        };
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user.Id;
    }

    private async Task<Guid> InboxIdAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.TaskLists.Where(l => l.UserId == userId && l.IsDefault).Select(l => l.Id).SingleAsync(Ct);
    }

    private async Task<Guid> AddListAsync(Guid userId, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var list = TaskList.Create(userId, name, factory.Time.GetUtcNow());
        context.TaskLists.Add(list);
        await context.SaveChangesAsync(Ct);
        return list.Id;
    }

    private async Task<bool> ListExistsAsync(Guid listId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.TaskLists.AnyAsync(l => l.Id == listId, Ct);
    }

    private async Task<List<string>> StoredTitlesAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Tasks.Where(t => t.UserId == userId).Select(t => t.Title).ToListAsync(Ct);
    }

    private sealed record SignedIn(Guid UserId) : ICurrentUser;

    /// <summary>
    /// Counts the <c>INSERT INTO [Tasks]</c> commands and points the one with the given <paramref name="number"/>
    /// (counting from 1) to a list that does not exist, so the database rejects that command only. Expects one task
    /// per command (<c>MaxBatchSize(1)</c>).
    /// </summary>
    private sealed class RejectInsertNumber(int number, Guid listId) : DbCommandInterceptor
    {
        private int _inserts;

        public int Inserts => Volatile.Read(ref _inserts);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Inspect(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Inspect(command);
            return ValueTask.FromResult(result);
        }

        private void Inspect(DbCommand command)
        {
            if (!command.CommandText.Contains("INSERT INTO [Tasks]", StringComparison.Ordinal))
            {
                return;
            }

            var listParameter = Assert.Single(command.Parameters.Cast<DbParameter>(), p => listId.Equals(p.Value));
            if (Interlocked.Increment(ref _inserts) == number)
            {
                listParameter.Value = Guid.CreateVersion7();
            }
        }
    }
}
