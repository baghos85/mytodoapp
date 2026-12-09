using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The budgets in the tables <c>AssistantUsage</c> and <c>AssistantAppUsage</c> (SPEC 11.9). Each operation uses its
/// own context from <see cref="IBudgetDbContextFactory"/>.
/// </summary>
internal sealed class AssistantBudget(
    IBudgetDbContextFactory contexts,
    IAssistantAccess access,
    TimeProvider timeProvider) : IAssistantBudget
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

    // Step 3.
    public Task SettleAsync(AssistantReservation reservation, long actualNanoUsd, CancellationToken ct) =>
        throw new NotImplementedException();

    // Step 3.
    public Task RefundAsync(AssistantReservation reservation, CancellationToken ct) =>
        throw new NotImplementedException();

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
}
