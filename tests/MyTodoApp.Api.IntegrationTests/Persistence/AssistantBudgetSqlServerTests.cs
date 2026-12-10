using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Persistence;

/// <summary>
/// The budget on real SQL Server (SPEC 11.16): parallel reservations never exceed either limit, also when they are
/// the first of their month. Called directly through <see cref="IAssistantBudget"/>, no model needed. Each test uses
/// its own month, because the app-wide row is shared by everyone.
/// </summary>
public sealed class AssistantBudgetSqlServerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int Parallel = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReserveAsync_ParallelFirstCallsOfOneUser_NeverExceedTheUserLimit()
    {
        factory.Time.UtcNow = new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero);
        await using var host = CreateHost(userLimitUsd: "0.000001", appLimitUsd: "1");
        var budget = host.Services.GetRequiredService<IAssistantBudget>();
        var userId = await AddUserAsync();

        // 20 × 100 nano-dollars against a limit of 1,000: exactly 10 fit, whatever the timing.
        var results = await Task.WhenAll(
            Enumerable.Range(0, Parallel).Select(_ => Task.Run(() => TryReserveAsync(budget, userId, 100))));

        Assert.Equal(10, results.Count(r => r is null));
        Assert.All(results.Where(r => r is not null), r => Assert.Equal(AssistantLimit.User, r));
        Assert.Equal(1000, await UserUsageAsync(userId, new DateOnly(2030, 1, 1)));
        Assert.Equal(1000, await AppUsageAsync(new DateOnly(2030, 1, 1)));
    }

    [Fact]
    public async Task ReserveAsync_ParallelCallsOfSeveralUsers_NeverExceedTheAppLimit()
    {
        factory.Time.UtcNow = new DateTimeOffset(2030, 2, 15, 12, 0, 0, TimeSpan.Zero);
        await using var host = CreateHost(userLimitUsd: "0.000001", appLimitUsd: "0.0000015");
        var budget = host.Services.GetRequiredService<IAssistantBudget>();
        Guid[] userIds = [await AddUserAsync(), await AddUserAsync(), await AddUserAsync()];

        // 3 users × 7 × 100 against an app limit of 1,500 (each user could take 700): exactly 15 fit.
        var results = await Task.WhenAll(userIds.SelectMany(userId =>
            Enumerable.Range(0, 7).Select(_ => Task.Run(() => TryReserveAsync(budget, userId, 100)))));

        Assert.Equal(15, results.Count(r => r is null));
        Assert.All(results.Where(r => r is not null), r => Assert.Equal(AssistantLimit.App, r));
        Assert.Equal(1500, await AppUsageAsync(new DateOnly(2030, 2, 1)));
        long usersTotal = 0;
        foreach (var userId in userIds)
        {
            usersTotal += await UserUsageAsync(userId, new DateOnly(2030, 2, 1));
        }

        Assert.Equal(1500, usersTotal);
    }

    [Fact]
    public async Task ReserveAsync_AccountDeleted_ThrowsAccountNotFoundAndReservesNothing()
    {
        factory.Time.UtcNow = new DateTimeOffset(2030, 3, 15, 12, 0, 0, TimeSpan.Zero);
        var budget = factory.Services.GetRequiredService<IAssistantBudget>();

        await Assert.ThrowsAsync<AccountNotFoundException>(
            () => budget.ReserveAsync(Guid.CreateVersion7(), 100, Ct));

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.AssistantUsage.AnyAsync(u => u.Month == new DateOnly(2030, 3, 1), Ct));
    }

    [Fact]
    public async Task ReserveAsync_MonthRowCreatedByAnotherRequestMeanwhile_IgnoresTheDuplicateAndReserves()
    {
        factory.Time.UtcNow = new DateTimeOffset(2030, 4, 15, 12, 0, 0, TimeSpan.Zero);
        var userId = await AddUserAsync();
        // Right before the budget inserts the user's month row, another request inserts it first.
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString, sql => sql.StartsWith("INSERT INTO [AssistantUsage]", StringComparison.Ordinal))
        {
            Sql = $"INSERT INTO AssistantUsage (UserId, Month, CostNanoUsd) VALUES ('{userId}', '2030-04-01', 0)",
        };
        var budget = new AssistantBudget(
            new InterceptedContexts(factory.ConnectionString, race, factory.Time),
            factory.Services.GetRequiredService<IAssistantAccess>(),
            factory.Time,
            NullLogger<AssistantBudget>.Instance);

        var reservation = await budget.ReserveAsync(userId, 100, Ct);

        Assert.Equal(1, race.Fired);
        Assert.Equal(100, reservation.NanoUsd);
        Assert.Equal(100, await UserUsageAsync(userId, new DateOnly(2030, 4, 1)));
    }

    [Fact]
    public void AddInfrastructure_Budget_IsOneSharedInstance()
    {
        var first = factory.Services.GetRequiredService<IAssistantBudget>();

        Assert.Same(first, factory.Services.GetRequiredService<IAssistantBudget>());
    }

    // The same database and clock, with small limits.
    private WebApplicationFactory<Program> CreateHost(string userLimitUsd, string appLimitUsd) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("Assistant:UserMonthlyLimitUsd", userLimitUsd)
            .UseSetting("Assistant:AppMonthlyLimitUsd", appLimitUsd));

    // The budget's contexts on this database, with an interceptor.
    private sealed class InterceptedContexts(
        string connectionString, ConcurrentWriteInterceptor interceptor, TimeProvider time) : IBudgetDbContextFactory
    {
        public AppDbContext CreateForReserve() => Create();

        public AppDbContext CreateForSettle() => Create();

        private AppDbContext Create() =>
            new(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(connectionString)
                .AddInterceptors(interceptor)
                .Options, time);
    }

    // Null when reserved, otherwise the limit that was reached.
    private static async Task<AssistantLimit?> TryReserveAsync(IAssistantBudget budget, Guid userId, long nanoUsd)
    {
        try
        {
            await budget.ReserveAsync(userId, nanoUsd, Ct);
            return null;
        }
        catch (AssistantLimitReachedException exception)
        {
            return exception.Limit;
        }
    }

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

    private async Task<long> UserUsageAsync(Guid userId, DateOnly month)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantUsage
            .Where(u => u.UserId == userId && u.Month == month)
            .Select(u => u.CostNanoUsd)
            .SingleAsync(Ct);
    }

    private async Task<long> AppUsageAsync(DateOnly month)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantAppUsage.Where(a => a.Month == month).Select(a => a.CostNanoUsd).SingleAsync(Ct);
    }
}
