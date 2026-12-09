using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The budgets in the tables <c>AssistantUsage</c> and <c>AssistantAppUsage</c> (SPEC 11.9). Each operation uses its
/// own context from <see cref="IBudgetDbContextFactory"/>.
/// </summary>
internal sealed partial class AssistantBudget(
    IBudgetDbContextFactory contexts,
    IAssistantAccess access,
    TimeProvider timeProvider,
    ILogger<AssistantBudget> logger) : IAssistantBudget
{
    public async Task<AssistantReservation> ReserveAsync(Guid userId, long worstNanoUsd, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(worstNanoUsd);

        var now = timeProvider.GetUtcNow();
        var month = AssistantMonth.Of(now);
        var limits = access.LimitsFor(userId);

        await using var db = contexts.CreateForReserve();
        await AddMissingMonthRowsAsync(db, userId, now, ct);

        // One short transaction, user first, then app (SPEC 11.9 step 2). Each UPDATE checks and adds in one step
        // under a row lock, so parallel requests, also on other replicas, can't both take the last nano-dollar.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(
            async token =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(token);

                var userRows = await db.AssistantUsage
                    .Where(u => u.UserId == userId && u.Month == month
                        && u.CostNanoUsd + worstNanoUsd <= limits.UserNanoUsd)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.CostNanoUsd, u => u.CostNanoUsd + worstNanoUsd), token);
                if (userRows != 1)
                {
                    throw new AssistantLimitReachedException(AssistantLimit.User, month);
                }

                var appRows = await db.AssistantAppUsage
                    .Where(a => a.Month == month && a.CostNanoUsd + worstNanoUsd <= limits.AppNanoUsd)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.CostNanoUsd, a => a.CostNanoUsd + worstNanoUsd), token);
                if (appRows != 1)
                {
                    // Leaving without a commit rolls back the user's part too.
                    throw new AssistantLimitReachedException(AssistantLimit.App, month);
                }

                await transaction.CommitAsync(token);
            },
            ct);

        return new AssistantReservation(userId, month, worstNanoUsd);
    }

    public async Task SettleAsync(AssistantReservation reservation, long actualNanoUsd, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentOutOfRangeException.ThrowIfNegative(actualNanoUsd);

        // Normally negative: the real cost is below the worst case. Added in the reserved month, not the current one.
        var difference = actualNanoUsd - reservation.NanoUsd;
        if (difference == 0)
        {
            return;
        }

        try
        {
            // Tried once, without the SQL retry (SPEC 11.9 step 5): a retry after a lost "committed" reply would give
            // the money back twice. Same order as reserving: user, then app.
            await using var db = contexts.CreateForSettle();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            await db.AssistantUsage
                .Where(u => u.UserId == reservation.UserId && u.Month == reservation.Month)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CostNanoUsd, u => u.CostNanoUsd + difference), ct);
            await db.AssistantAppUsage
                .Where(a => a.Month == reservation.Month)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.CostNanoUsd, a => a.CostNanoUsd + difference), ct);

            await transaction.CommitAsync(ct);
        }
        // SqlClient may report a cancellation as a SqlException: a cancelled settle is rethrown either way.
        catch (Exception exception) when (exception is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            // The reservation stays: the user is charged the worst case for this call, never too little.
            LogSettleFailed(exception, reservation.UserId, reservation.Month);
        }
    }

    public Task RefundAsync(AssistantReservation reservation, CancellationToken ct) =>
        SettleAsync(reservation, actualNanoUsd: 0, ct);

    // The first call of a month creates the rows, each in its own save. A duplicate key means another request
    // created the row meanwhile, which is fine: it exists now.
    private static async Task AddMissingMonthRowsAsync(AppDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var month = AssistantMonth.Of(now);

        if (!await db.AssistantUsage.AnyAsync(u => u.UserId == userId && u.Month == month, ct))
        {
            await AddIgnoringDuplicateAsync(db, AssistantUsage.Start(userId, now), ct);
        }

        if (!await db.AssistantAppUsage.AnyAsync(a => a.Month == month, ct))
        {
            await AddIgnoringDuplicateAsync(db, AssistantAppUsage.Start(now), ct);
        }
    }

    private static async Task AddIgnoringDuplicateAsync(AppDbContext db, object row, CancellationToken ct)
    {
        db.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (ConflictException)
        {
            // Another request created the same row first.
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Settling the assistant budget of user {UserId} for {Month} failed; the reservation stays")]
    private partial void LogSettleFailed(Exception exception, Guid userId, DateOnly month);
}
