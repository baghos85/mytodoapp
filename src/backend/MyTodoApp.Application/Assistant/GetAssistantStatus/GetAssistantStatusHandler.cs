using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.Assistant.GetAssistantStatus;

/// <summary>
/// Whether the current user may use the assistant and how much of this UTC month's allowance is used (SPEC 11.4,
/// endpoint 25; 11.9). The UI shows or hides the assistant with it.
/// </summary>
public sealed class GetAssistantStatusHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IAssistantAccess access,
    TimeProvider timeProvider)
    : IQueryHandler<GetAssistantStatusQuery, AssistantStatusDto>
{
    public async Task<AssistantStatusDto> HandleAsync(GetAssistantStatusQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (!access.IsAllowed(userId))
        {
            return AssistantStatusDto.NotAvailable;
        }

        var month = AssistantMonth.Of(timeProvider.GetUtcNow());
        var limits = access.LimitsFor(userId);

        var userUsed = await db.AssistantUsage
            .AsNoTracking()
            .Where(u => u.UserId == userId && u.Month == month)
            .Select(u => u.CostNanoUsd)
            .SingleOrDefaultAsync(ct);
        var appUsed = await db.AssistantAppUsage
            .AsNoTracking()
            .Where(a => a.Month == month)
            .Select(a => a.CostNanoUsd)
            .SingleOrDefaultAsync(ct);

        // "Used >= limit", the user's limit first, as before a message is sent (SPEC 11.9).
        AssistantLimit? limitReached =
            userUsed >= limits.UserNanoUsd ? AssistantLimit.User
            : appUsed >= limits.AppNanoUsd ? AssistantLimit.App
            : null;

        var resetsAt = AssistantMonth.NextReset(month).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        return new AssistantStatusDto(true, UsedPercent(userUsed, limits.UserNanoUsd), limitReached, resetsAt);
    }

    // Rounded down and kept within 0 to 100; a used-up or zero allowance is 100.
    private static int UsedPercent(long used, long limit)
    {
        if (used >= limit)
        {
            return 100;
        }

        return used <= 0 ? 0 : (int)(used * 100 / limit);
    }
}
