using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantBudgetTests : IDisposable
{
    private static readonly DateOnly November = new(2026, 11, 1);

    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task ReserveAsync_FirstCallOfTheMonth_CreatesBothRowsWithTheAmount()
    {
        var userId = await _database.AddUserAsync(Ct);

        var reservation = await CreateBudget().ReserveAsync(userId, 300, Ct);

        Assert.Equal(new AssistantReservation(userId, November, 300), reservation);
        Assert.Equal(300, await UserUsageAsync(userId, November));
        Assert.Equal(300, await AppUsageAsync(November));
    }

    [Fact]
    public async Task ReserveAsync_TwoCalls_AddsBoth()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget();

        await budget.ReserveAsync(userId, 300, Ct);
        await budget.ReserveAsync(userId, 200, Ct);

        Assert.Equal(500, await UserUsageAsync(userId, November));
        Assert.Equal(500, await AppUsageAsync(November));
    }

    [Fact]
    public async Task ReserveAsync_ExactlyUpToBothLimits_IsAllowed()
    {
        var userId = await _database.AddUserAsync(Ct);

        await CreateBudget(userLimit: 1000, appLimit: 1000).ReserveAsync(userId, 1000, Ct);

        Assert.Equal(1000, await UserUsageAsync(userId, November));
    }

    [Fact]
    public async Task ReserveAsync_OverTheUserLimit_ThrowsUserLimitAndReservesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget(userLimit: 1000);
        await budget.ReserveAsync(userId, 600, Ct);

        var exception = await Assert.ThrowsAsync<AssistantLimitReachedException>(
            () => budget.ReserveAsync(userId, 500, Ct));

        Assert.Equal(AssistantLimit.User, exception.Limit);
        Assert.Equal(600, await UserUsageAsync(userId, November));
        Assert.Equal(600, await AppUsageAsync(November));
    }

    [Fact]
    public async Task ReserveAsync_OverTheAppLimit_ThrowsAppLimitAndRollsBackTheUserPart()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget(userLimit: 10_000, appLimit: 1000);
        await budget.ReserveAsync(otherUserId, 800, Ct);

        var exception = await Assert.ThrowsAsync<AssistantLimitReachedException>(
            () => budget.ReserveAsync(userId, 300, Ct));

        Assert.Equal(AssistantLimit.App, exception.Limit);
        Assert.Equal(0, await UserUsageAsync(userId, November));
        Assert.Equal(800, await AppUsageAsync(November));
    }

    [Fact]
    public async Task ReserveAsync_NextMonth_StartsFromZero()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget(userLimit: 1000);
        await budget.ReserveAsync(userId, 1000, Ct);
        _database.Time.UtcNow = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        var reservation = await budget.ReserveAsync(userId, 400, Ct);

        Assert.Equal(new DateOnly(2026, 12, 1), reservation.Month);
        Assert.Equal(1000, await UserUsageAsync(userId, November));
        Assert.Equal(400, await UserUsageAsync(userId, reservation.Month));
    }

    [Fact]
    public async Task ReserveAsync_NegativeAmount_Throws()
    {
        var userId = await _database.AddUserAsync(Ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CreateBudget().ReserveAsync(userId, -1, Ct));
    }

    private AssistantBudget CreateBudget(long userLimit = 2_000_000_000, long appLimit = 10_000_000_000) =>
        new(new SqliteContexts(_database), new FixedLimits(new AssistantLimits(userLimit, appLimit)), _database.Time);

    private async Task<long> UserUsageAsync(Guid userId, DateOnly month)
    {
        await using var context = _database.CreateContext();
        return await context.AssistantUsage
            .Where(u => u.UserId == userId && u.Month == month)
            .Select(u => u.CostNanoUsd)
            .SingleOrDefaultAsync(Ct);
    }

    private async Task<long> AppUsageAsync(DateOnly month)
    {
        await using var context = _database.CreateContext();
        return await context.AssistantAppUsage.Where(a => a.Month == month).Select(a => a.CostNanoUsd).SingleAsync(Ct);
    }

    // SQLite has no retry, so both kinds are the same context here; SQL Server's difference is tested elsewhere.
    private sealed class SqliteContexts(SqliteTestDatabase database) : IBudgetDbContextFactory
    {
        public AppDbContext CreateForReserve() => database.CreateContext();

        public AppDbContext CreateForSettle() => database.CreateContext();
    }

    private sealed class FixedLimits(AssistantLimits limits) : IAssistantAccess
    {
        public bool IsAllowed(Guid userId) => true;

        public AssistantLimits LimitsFor(Guid userId) => limits;
    }
}
