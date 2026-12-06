using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Application.UnitTests.Identity;

/// <summary>
/// <see cref="IdentityService"/> over a real <see cref="UserManager{TUser}"/> and <see cref="AppDbContext"/> on
/// SQLite (ADR-022). The SQL Server behaviour (execution strategy, cascades) is covered by the API integration tests.
/// </summary>
public sealed class IdentityServiceTests : IDisposable
{
    private const string Password = "Secret123";

    private readonly SqliteTestDatabase _database = new();
    private readonly ServiceProvider _provider;

    public IdentityServiceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_database.Time);
        services.AddScoped(_ => _database.CreateContext());
        // Password rules as in the Api's AuthSetup (SPEC 5.5: no non-alphanumeric character required).
        services.AddIdentityCore<User>(o => o.Password.RequireNonAlphanumeric = false)
            .AddEntityFrameworkStores<AppDbContext>();
        services.AddScoped<IdentityService>();
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _provider.Dispose();
        _database.Dispose();
    }

    [Fact]
    public async Task FindEmailAsync_ExistingUser_ReturnsEmail()
    {
        var userId = await CreateUserAsync("ada@example.com");

        var email = await InScopeAsync(service => service.FindEmailAsync(userId, Ct));

        Assert.Equal("ada@example.com", email);
    }

    [Fact]
    public async Task FindEmailAsync_UnknownUser_ReturnsNull()
    {
        await CreateUserAsync("ada@example.com");

        var email = await InScopeAsync(service => service.FindEmailAsync(Guid.CreateVersion7(), Ct));

        Assert.Null(email);
    }

    [Fact]
    public async Task UserExistsAsync_ExistingUser_ReturnsTrue()
    {
        var userId = await CreateUserAsync("ada@example.com");

        var exists = await InScopeAsync(service => service.UserExistsAsync(userId, Ct));

        Assert.True(exists);
    }

    [Fact]
    public async Task UserExistsAsync_UnknownUser_ReturnsFalse()
    {
        await CreateUserAsync("ada@example.com");

        var exists = await InScopeAsync(service => service.UserExistsAsync(Guid.CreateVersion7(), Ct));

        Assert.False(exists);
    }

    [Theory]
    [InlineData(Password, true)]
    [InlineData("Secret124", false)]
    [InlineData("secret123", false)]
    [InlineData("", false)]
    public async Task CheckPasswordAsync_ExistingUser_ReturnsWhetherPasswordMatches(string password, bool expected)
    {
        var userId = await CreateUserAsync("ada@example.com");

        var matches = await InScopeAsync(service => service.CheckPasswordAsync(userId, password, Ct));

        Assert.Equal(expected, matches);
    }

    [Fact]
    public async Task CheckPasswordAsync_UnknownUser_ReturnsFalse()
    {
        var matches = await InScopeAsync(service => service.CheckPasswordAsync(Guid.CreateVersion7(), Password, Ct));

        Assert.False(matches);
    }

    [Fact]
    public async Task DeleteUserAndDataAsync_UserWithListsAndTasks_DeletesAllOfItAndNothingOfOtherUsers()
    {
        var userId = await CreateUserAsync("ada@example.com");
        var otherId = await CreateUserAsync("grace@example.com");
        await AddListWithTaskAsync(userId);
        await AddListWithTaskAsync(otherId);

        await InScopeAsync(async service =>
        {
            await service.DeleteUserAndDataAsync(userId, Ct);
            return true;
        });

        await using var context = _database.CreateContext();
        Assert.False(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.False(await context.TaskLists.AnyAsync(l => l.UserId == userId, Ct));
        Assert.False(await context.Tasks.AnyAsync(t => t.UserId == userId, Ct));
        Assert.True(await context.Users.AnyAsync(u => u.Id == otherId, Ct));
        // Other user's Inbox + list, and the task in each.
        Assert.Equal(2, await context.TaskLists.CountAsync(l => l.UserId == otherId, Ct));
        Assert.Equal(2, await context.Tasks.CountAsync(t => t.UserId == otherId, Ct));
    }

    [Fact]
    public async Task DeleteUserAndDataAsync_UserWithAssistantTurns_DeletesThemAndNotOtherUsers()
    {
        var userId = await CreateUserAsync("ada@example.com");
        var otherId = await CreateUserAsync("grace@example.com");
        await AddTurnsAsync(userId);
        await AddTurnsAsync(otherId);

        await InScopeAsync(async service =>
        {
            await service.DeleteUserAndDataAsync(userId, Ct);
            return true;
        });

        await using var context = _database.CreateContext();
        Assert.False(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.False(await context.AssistantTurns.AnyAsync(t => t.UserId == userId, Ct));
        Assert.Equal(2, await context.AssistantTurns.CountAsync(t => t.UserId == otherId, Ct));
    }

    [Fact]
    public async Task DeleteUserAndDataAsync_UserWithAssistantUsage_DeletesItAndKeepsAppUsageAndOtherUsers()
    {
        var userId = await CreateUserAsync("ada@example.com");
        var otherId = await CreateUserAsync("grace@example.com");
        await AddUsageAsync(userId);
        await AddUsageAsync(otherId);
        await using (var setup = _database.CreateContext())
        {
            setup.AssistantAppUsage.Add(AssistantAppUsage.Start(_database.Time.GetUtcNow()));
            await setup.SaveChangesAsync(Ct);
        }

        await InScopeAsync(async service =>
        {
            await service.DeleteUserAndDataAsync(userId, Ct);
            return true;
        });

        await using var context = _database.CreateContext();
        Assert.False(await context.AssistantUsage.AnyAsync(u => u.UserId == userId, Ct));
        Assert.Equal(2, await context.AssistantUsage.CountAsync(u => u.UserId == otherId, Ct));
        Assert.Equal(1, await context.AssistantAppUsage.CountAsync(Ct));
    }

    [Fact]
    public async Task DeleteUserAndDataAsync_UnknownUser_DeletesNothing()
    {
        var userId = await CreateUserAsync("ada@example.com");

        await InScopeAsync(async service =>
        {
            await service.DeleteUserAndDataAsync(Guid.CreateVersion7(), Ct);
            return true;
        });

        await using var context = _database.CreateContext();
        Assert.True(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.True(await context.TaskLists.AnyAsync(l => l.UserId == userId, Ct));
    }

    [Fact]
    public async Task DeleteUserAndDataAsync_UserDeleteFails_ThrowsAndRollsBackListsAndTasks()
    {
        var userId = await CreateUserAsync("ada@example.com");
        await AddListWithTaskAsync(userId);

        await using (var scope = _provider.CreateAsyncScope())
        {
            // Same scoped AppDbContext for the user store and the service, as in the app.
            var userManager = ActivatorUtilities.CreateInstance<FailingDeleteUserManager>(scope.ServiceProvider);
            var service = new IdentityService(userManager, scope.ServiceProvider.GetRequiredService<AppDbContext>());

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.DeleteUserAndDataAsync(userId, Ct));
            Assert.Equal("Deleting the user failed: " + FailingDeleteUserManager.ErrorCode, exception.Message);
        }

        await using var context = _database.CreateContext();
        Assert.True(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.Equal(2, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
        Assert.Equal(2, await context.Tasks.CountAsync(t => t.UserId == userId, Ct));
    }

    [Fact]
    public async Task DeleteUserAndDataAsync_UserChangedMeanwhile_ThrowsConflictWithoutRetryAndDeletesNothing()
    {
        var userId = await CreateUserAsync("ada@example.com");
        await AddListWithTaskAsync(userId);
        ConcurrencyFailingDeleteUserManager userManager;

        await using (var scope = _provider.CreateAsyncScope())
        {
            userManager = ActivatorUtilities.CreateInstance<ConcurrencyFailingDeleteUserManager>(scope.ServiceProvider);
            var service = new IdentityService(userManager, scope.ServiceProvider.GetRequiredService<AppDbContext>());

            var exception = await Assert.ThrowsAsync<ConflictException>(() => service.DeleteUserAndDataAsync(userId, Ct));
            Assert.Equal(AppDbContext.ConcurrentChangeMessage, exception.Message);
        }

        Assert.Equal(1, userManager.DeleteCalls);
        await using var context = _database.CreateContext();
        Assert.True(await context.Users.AnyAsync(u => u.Id == userId, Ct));
        Assert.Equal(2, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
        Assert.Equal(2, await context.Tasks.CountAsync(t => t.UserId == userId, Ct));
    }

    private async Task<T> InScopeAsync<T>(Func<IdentityService, Task<T>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IdentityService>());
    }

    private async Task<Guid> CreateUserAsync(string email)
    {
        await using var scope = _provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = new User { Email = email, UserName = email };
        var result = await userManager.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Code)));
        return user.Id;
    }

    // Adds a list with one task, plus one task in the Inbox.
    private async Task AddListWithTaskAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var now = _database.Time.GetUtcNow();
        var inbox = await context.TaskLists.SingleAsync(l => l.UserId == userId && l.IsDefault, Ct);
        var list = TaskList.Create(userId, "Groceries", now);
        context.TaskLists.Add(list);
        context.Tasks.AddRange(
            TodoTask.Create(userId, list.Id, "Milk", null, null, TaskPriority.Medium, now),
            TodoTask.Create(userId, inbox.Id, "Call Bob", null, null, TaskPriority.Medium, now));
        await context.SaveChangesAsync(Ct);
    }

    // Adds a finished turn and a running one.
    private async Task AddTurnsAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var now = _database.Time.GetUtcNow();
        var finished = AssistantTurn.Start(userId, Guid.CreateVersion7(), "Add milk", now);
        finished.Finish(AssistantTurnStatus.Completed);
        context.AssistantTurns.AddRange(finished, AssistantTurn.Start(userId, Guid.CreateVersion7(), "And bread", now));
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>A <see cref="UserManager{TUser}"/> whose <c>DeleteAsync</c> fails without touching the store.</summary>
    private sealed class FailingDeleteUserManager(
        IUserStore<User> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<User> passwordHasher,
        IEnumerable<IUserValidator<User>> userValidators,
        IEnumerable<IPasswordValidator<User>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<User>> logger)
        : UserManager<User>(
            store,
            optionsAccessor,
            passwordHasher,
            userValidators,
            passwordValidators,
            keyNormalizer,
            errors,
            services,
            logger)
    {
        public const string ErrorCode = "TestDeleteFailure";

        public override Task<IdentityResult> DeleteAsync(User user) =>
            Task.FromResult(IdentityResult.Failed(new IdentityError { Code = ErrorCode, Description = "Failed." }));
    }

    // Adds usage rows for this month and the month before.
    private async Task AddUsageAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var now = _database.Time.GetUtcNow();
        context.AssistantUsage.AddRange(
            AssistantUsage.Start(userId, now),
            AssistantUsage.Start(userId, now.AddMonths(-1)));
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>A <see cref="UserManager{TUser}"/> whose <c>DeleteAsync</c> always reports Identity's concurrency failure.</summary>
    private sealed class ConcurrencyFailingDeleteUserManager(
        IUserStore<User> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<User> passwordHasher,
        IEnumerable<IUserValidator<User>> userValidators,
        IEnumerable<IPasswordValidator<User>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<User>> logger)
        : UserManager<User>(
            store,
            optionsAccessor,
            passwordHasher,
            userValidators,
            passwordValidators,
            keyNormalizer,
            errors,
            services,
            logger)
    {
        public int DeleteCalls { get; private set; }

        public override Task<IdentityResult> DeleteAsync(User user)
        {
            DeleteCalls++;
            return Task.FromResult(IdentityResult.Failed(ErrorDescriber.ConcurrencyFailure()));
        }
    }
}
