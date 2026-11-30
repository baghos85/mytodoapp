using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Common;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Application.UnitTests.Common;

/// <summary>Provider-independent <see cref="AppDbContext"/> behaviour, on SQLite (ADR-022).</summary>
public sealed class AppDbContextTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task SaveChangesAsync_NewUser_CreatesExactlyOneInboxInSameSave()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = NewUser("ada@example.com");

        await using (var context = _database.CreateContext())
        {
            context.Users.Add(user);
            var written = await context.SaveChangesAsync(ct);

            // One save wrote both rows: the user and its Inbox.
            Assert.Equal(2, written);
        }

        await using var fresh = _database.CreateContext();
        var lists = await fresh.TaskLists.Where(l => l.UserId == user.Id).ToListAsync(ct);
        var inbox = Assert.Single(lists);
        Assert.True(inbox.IsDefault);
        Assert.Equal(TaskList.InboxName, inbox.Name);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, inbox.CreatedAt);
    }

    [Fact]
    public void SaveChanges_NewUser_CreatesExactlyOneInbox()
    {
        var user = NewUser("ada@example.com");

        using (var context = _database.CreateContext())
        {
            context.Users.Add(user);
            context.SaveChanges();
        }

        using var fresh = _database.CreateContext();
        var inbox = Assert.Single(fresh.TaskLists.Where(l => l.UserId == user.Id).ToList());
        Assert.True(inbox.IsDefault);
    }

    [Fact]
    public async Task SaveChangesAsync_SeveralNewUsers_CreatesOneInboxEach()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = NewUser("ada@example.com");
        var second = NewUser("grace@example.com");

        await using (var context = _database.CreateContext())
        {
            context.Users.AddRange(first, second);
            await context.SaveChangesAsync(ct);
        }

        await using var fresh = _database.CreateContext();
        Assert.Single(await fresh.TaskLists.Where(l => l.UserId == first.Id).ToListAsync(ct));
        Assert.Single(await fresh.TaskLists.Where(l => l.UserId == second.Id).ToListAsync(ct));
    }

    [Fact]
    public async Task SaveChangesAsync_ExistingUserModified_DoesNotAddAnotherInbox()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = NewUser("ada@example.com");
        await using (var context = _database.CreateContext())
        {
            context.Users.Add(user);
            await context.SaveChangesAsync(ct);
        }

        await using (var context = _database.CreateContext())
        {
            var stored = await context.Users.SingleAsync(u => u.Id == user.Id, ct);
            stored.PhoneNumber = "+33123456789";
            await context.SaveChangesAsync(ct);
        }

        await using var fresh = _database.CreateContext();
        Assert.Single(await fresh.TaskLists.Where(l => l.UserId == user.Id).ToListAsync(ct));
    }

    [Fact]
    public async Task SaveChangesAsync_NewUserWithPendingInbox_DoesNotAddASecondInbox()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = NewUser("ada@example.com");

        await using (var context = _database.CreateContext())
        {
            context.Users.Add(user);
            context.TaskLists.Add(TaskList.CreateInbox(user.Id, _database.Time.GetUtcNow()));
            await context.SaveChangesAsync(ct);
        }

        await using var fresh = _database.CreateContext();
        Assert.Single(await fresh.TaskLists.Where(l => l.UserId == user.Id).ToListAsync(ct));
    }

    [Fact]
    public async Task ReadBack_DateTimeColumns_HaveUtcKind()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = NewUser("ada@example.com");
        Guid taskId;
        await using (var context = _database.CreateContext())
        {
            context.Users.Add(user);
            await context.SaveChangesAsync(ct);

            var inbox = await context.TaskLists.SingleAsync(l => l.UserId == user.Id, ct);
            var task = TodoTask.Create(
                user.Id, inbox.Id, "Buy milk", null, new DateOnly(2026, 12, 1), TaskPriority.Low, _database.Time.GetUtcNow());
            _database.Time.Advance(TimeSpan.FromMinutes(1));
            task.Complete(_database.Time.GetUtcNow());
            context.Tasks.Add(task);
            await context.SaveChangesAsync(ct);
            taskId = task.Id;
        }

        await using var fresh = _database.CreateContext();
        var stored = await fresh.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId, ct);
        Assert.Equal(DateTimeKind.Utc, stored.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, stored.UpdatedAt.Kind);
        Assert.NotNull(stored.CompletedAt);
        Assert.Equal(DateTimeKind.Utc, stored.CompletedAt.Value.Kind);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, stored.CompletedAt.Value);
        Assert.Equal(new DateOnly(2026, 12, 1), stored.DueDate);
        Assert.Equal(TaskPriority.Low, stored.Priority);

        var list = await fresh.TaskLists.AsNoTracking().SingleAsync(l => l.UserId == user.Id, ct);
        Assert.Equal(DateTimeKind.Utc, list.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, list.UpdatedAt.Kind);
    }

    [Fact]
    public void AddInfrastructure_DbContextOptions_SensitiveDataLoggingIsOff()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider());
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Never opened: only the options are built.
                ["ConnectionStrings:AppDb"] = "Server=localhost;Database=Unused;Integrated Security=True",
            })
            .Build();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>();

        var core = options.FindExtension<CoreOptionsExtension>();
        Assert.False(core?.IsSensitiveDataLoggingEnabled ?? false);
    }

    [Fact]
    public void AddInfrastructure_MissingConnectionString_ThrowsWhenContextIsCreated()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedTimeProvider());
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var exception = Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<AppDbContext>());

        Assert.Contains("ConnectionStrings:AppDb", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Succeeds_StartsWithEmptyTrackerAndCommits()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);

        await using (var context = _database.CreateContext())
        {
            context.TaskLists.Add(TaskList.Create(userId, "Stale", _database.Time.GetUtcNow()));
            await context.ExecuteInTransactionAsync(
                async token =>
                {
                    Assert.Empty(context.ChangeTracker.Entries());
                    context.TaskLists.Add(TaskList.Create(userId, "Saved", _database.Time.GetUtcNow()));
                    await context.SaveChangesAsync(token);
                },
                ct);
        }

        await using var fresh = _database.CreateContext();
        Assert.Equal(
            ["Saved"],
            await fresh.TaskLists.Where(l => l.UserId == userId && !l.IsDefault).Select(l => l.Name).ToListAsync(ct));
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_LosesRace_RollsBackAndThrowsConflictWithCauseWithoutRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        var attempts = 0;
        var cause = new DbUpdateConcurrencyException("Lost race.");

        await using (var context = _database.CreateContext())
        {
            var exception = await Assert.ThrowsAsync<ConflictException>(() => context.ExecuteInTransactionAsync(
                async token =>
                {
                    attempts++;
                    context.TaskLists.Add(TaskList.Create(userId, "Partial", _database.Time.GetUtcNow()));
                    await context.SaveChangesAsync(token);
                    throw cause;
                },
                ct));

            Assert.Equal(AppDbContext.ConcurrentChangeMessage, exception.Message);
            Assert.Same(cause, exception.InnerException);
        }

        Assert.Equal(1, attempts);
        await using var fresh = _database.CreateContext();
        Assert.False(await fresh.TaskLists.AnyAsync(l => l.UserId == userId && !l.IsDefault, ct));
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_OtherException_PropagatesAndRollsBack()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        var attempts = 0;

        await using (var context = _database.CreateContext())
        {
            await Assert.ThrowsAsync<TaskListNotFoundException>(() => context.ExecuteInTransactionAsync(
                async token =>
                {
                    attempts++;
                    context.TaskLists.Add(TaskList.Create(userId, "Partial", _database.Time.GetUtcNow()));
                    await context.SaveChangesAsync(token);
                    throw new TaskListNotFoundException();
                },
                ct));
        }

        Assert.Equal(1, attempts);
        await using var fresh = _database.CreateContext();
        Assert.False(await fresh.TaskLists.AnyAsync(l => l.UserId == userId && !l.IsDefault, ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveChangesAsync_TaskDeletedMeanwhile_ThrowsTaskNotFoundWithCause(bool delete)
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        await AddInboxTasksAsync(userId, 1, ct);
        await using var context = _database.CreateContext();
        var task = await context.Tasks.SingleAsync(ct);
        await DeleteAllTasksElsewhereAsync(ct);
        if (delete)
        {
            context.Tasks.Remove(task);
        }
        else
        {
            task.Complete(_database.Time.GetUtcNow());
        }

        var exception = await Assert.ThrowsAsync<TaskNotFoundException>(() => context.SaveChangesAsync(ct));

        Assert.IsType<DbUpdateConcurrencyException>(exception.InnerException);
    }

    [Fact]
    public async Task SaveChangesAsync_ListDeletedMeanwhile_ThrowsTaskListNotFoundWithCause()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        await using var context = _database.CreateContext();
        var list = TaskList.Create(userId, "Work", _database.Time.GetUtcNow());
        context.TaskLists.Add(list);
        await context.SaveChangesAsync(ct);
        await using (var other = _database.CreateContext())
        {
            await other.TaskLists.Where(l => l.Id == list.Id).ExecuteDeleteAsync(ct);
        }

        list.Rename("Office", _database.Time.GetUtcNow());
        var exception = await Assert.ThrowsAsync<TaskListNotFoundException>(() => context.SaveChangesAsync(ct));

        Assert.IsType<DbUpdateConcurrencyException>(exception.InnerException);
    }

    [Fact]
    public async Task SaveChangesAsync_UserChangedMeanwhile_IsNotTranslated()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        await using var context = _database.CreateContext();
        var user = await context.Users.SingleAsync(u => u.Id == userId, ct);
        await using (var other = _database.CreateContext())
        {
            await other.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.ConcurrencyStamp, "changed"), ct);
        }

        // Identity handles this one itself.
        user.PhoneNumber = "+33123456789";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_TaskDeletedMeanwhile_ThrowsConflictNotNotFound()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        await AddInboxTasksAsync(userId, 1, ct);
        await using var context = _database.CreateContext();

        await Assert.ThrowsAsync<ConflictException>(() => context.ExecuteInTransactionAsync(
            async token =>
            {
                context.Tasks.Remove(await context.Tasks.SingleAsync(token));
                // Same connection, so inside this transaction; what matters is that the row is gone.
                await context.Database.ExecuteSqlRawAsync("DELETE FROM Tasks", token);
                await context.SaveChangesAsync(token);
            },
            ct));
    }

    [Fact]
    public async Task DeleteTasksAsync_MoreThanOneChunk_DeletesOnlyMatchingTasksOfThatUser()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        var otherId = await _database.AddUserAsync(ct);
        var ids = await AddInboxTasksAsync(userId, 1_002, ct);
        var otherIds = await AddInboxTasksAsync(otherId, 2, ct);
        var kept = ids[0];

        await using (var context = _database.CreateContext())
        {
            await context.ExecuteInTransactionAsync(
                async token =>
                {
                    await context.DeleteTasksAsync(userId, t => t.Id != kept, token);
                    Assert.Empty(context.ChangeTracker.Entries());
                },
                ct);
        }

        await using var fresh = _database.CreateContext();
        Assert.Equal(
            otherIds.Append(kept).Order(),
            (await fresh.Tasks.Select(t => t.Id).ToListAsync(ct)).Order());
    }

    [Fact]
    public async Task DeleteTasksAsync_OutsideTransaction_ThrowsAndDeletesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = await _database.AddUserAsync(ct);
        await AddInboxTasksAsync(userId, 1, ct);
        await using var context = _database.CreateContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.DeleteTasksAsync(userId, _ => true, ct));

        Assert.Equal(1, await context.Tasks.CountAsync(ct));
    }

    private async Task DeleteAllTasksElsewhereAsync(CancellationToken ct)
    {
        await using var other = _database.CreateContext();
        await other.Tasks.ExecuteDeleteAsync(ct);
    }

    private async Task<List<Guid>> AddInboxTasksAsync(Guid userId, int count, CancellationToken ct)
    {
        await using var context = _database.CreateContext();
        var inbox = await context.TaskLists.SingleAsync(l => l.UserId == userId && l.IsDefault, ct);
        var now = _database.Time.GetUtcNow();
        var tasks = Enumerable.Range(0, count)
            .Select(i => TodoTask.Create(userId, inbox.Id, $"Task {i}", null, null, TaskPriority.Medium, now))
            .ToList();
        context.Tasks.AddRange(tasks);
        await context.SaveChangesAsync(ct);
        return tasks.ConvertAll(t => t.Id);
    }

    private static User NewUser(string email) => new()
    {
        Email = email,
        UserName = email,
        NormalizedEmail = email.ToUpperInvariant(),
        NormalizedUserName = email.ToUpperInvariant(),
        SecurityStamp = Guid.NewGuid().ToString(),
    };
}
