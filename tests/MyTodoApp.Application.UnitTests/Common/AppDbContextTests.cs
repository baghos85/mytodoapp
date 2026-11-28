using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

    private static User NewUser(string email) => new()
    {
        Email = email,
        UserName = email,
        NormalizedEmail = email.ToUpperInvariant(),
        NormalizedUserName = email.ToUpperInvariant(),
        SecurityStamp = Guid.NewGuid().ToString(),
    };
}
