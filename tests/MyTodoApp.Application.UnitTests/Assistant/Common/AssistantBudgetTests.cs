using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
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

    private readonly CapturingLogger<AssistantBudget> _logger = new();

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

    [Fact]
    public async Task SettleAsync_LowerRealCost_GivesTheDifferenceBack()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget();
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);

        await budget.SettleAsync(reservation, 300, Ct);

        Assert.Equal(300, await UserUsageAsync(userId, November));
        Assert.Equal(300, await AppUsageAsync(November));
    }

    [Fact]
    public async Task SettleAsync_HigherRealCost_AddsTheDifferenceEvenOverTheLimit()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget(userLimit: 1000, appLimit: 1000);
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);

        await budget.SettleAsync(reservation, 1200, Ct);

        Assert.Equal(1200, await UserUsageAsync(userId, November));
        Assert.Equal(1200, await AppUsageAsync(November));
    }

    [Fact]
    public async Task SettleAsync_AfterTheMonthChanged_SettlesTheReservedMonth()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget();
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);
        _database.Time.UtcNow = new DateTimeOffset(2026, 12, 1, 0, 0, 1, TimeSpan.Zero);

        await budget.SettleAsync(reservation, 300, Ct);

        Assert.Equal(300, await UserUsageAsync(userId, November));
        Assert.Equal(300, await AppUsageAsync(November));
        await using var context = _database.CreateContext();
        Assert.False(await context.AssistantUsage.AnyAsync(u => u.Month == new DateOnly(2026, 12, 1), Ct));
    }

    [Fact]
    public async Task RefundAsync_Reservation_GivesEverythingBack()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget();
        await budget.ReserveAsync(userId, 200, Ct);
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);

        await budget.RefundAsync(reservation, Ct);

        Assert.Equal(200, await UserUsageAsync(userId, November));
        Assert.Equal(200, await AppUsageAsync(November));
    }

    [Fact]
    public async Task SettleAsync_DatabaseFails_LogsOnceTriesOnceAndKeepsTheReservation()
    {
        var userId = await _database.AddUserAsync(Ct);
        var failing = new FailingSettleContexts(_database);
        var budget = CreateBudget(failing);
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);

        await budget.SettleAsync(reservation, 300, Ct);

        Assert.Equal(1, failing.SettleAttempts);
        Assert.Equal(1000, await UserUsageAsync(userId, November));
        Assert.Equal(1000, await AppUsageAsync(November));
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(
            "Settling the assistant budget of user {UserId} for {Month} failed; the reservation stays",
            entry.Property("{OriginalFormat}"));
    }

    [Fact]
    public async Task SettleAsync_Cancelled_ThrowsAndKeepsTheReservation()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget();
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => budget.SettleAsync(reservation, 300, new CancellationToken(canceled: true)));

        Assert.Equal(1000, await UserUsageAsync(userId, November));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task SettleAsync_NegativeRealCost_Throws()
    {
        var userId = await _database.AddUserAsync(Ct);
        var budget = CreateBudget();
        var reservation = await budget.ReserveAsync(userId, 1000, Ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => budget.SettleAsync(reservation, -1, Ct));
    }

    private AssistantBudget CreateBudget(long userLimit = 2_000_000_000, long appLimit = 10_000_000_000) =>
        CreateBudget(new SqliteContexts(_database), userLimit, appLimit);

    private AssistantBudget CreateBudget(
        IBudgetDbContextFactory contexts, long userLimit = 2_000_000_000, long appLimit = 10_000_000_000) =>
        new(contexts, new FixedLimits(new AssistantLimits(userLimit, appLimit)), _database.Time, _logger);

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

    // Reserving works; every settle attempt fails, like a dropped connection.
    private sealed class FailingSettleContexts(SqliteTestDatabase database) : IBudgetDbContextFactory
    {
        public int SettleAttempts { get; private set; }

        public AppDbContext CreateForReserve() => database.CreateContext();

        public AppDbContext CreateForSettle()
        {
            SettleAttempts++;
            throw new InvalidOperationException("The connection was lost.");
        }
    }

    private sealed class FixedLimits(AssistantLimits limits) : IAssistantAccess
    {
        public bool IsAllowed(Guid userId) => true;

        public AssistantLimits LimitsFor(Guid userId) => limits;
    }
}
