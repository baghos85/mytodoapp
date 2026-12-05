using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The stored conversation of one user: their turns (SPEC 11.3, 11.7).</summary>
public static class AssistantConversation
{
    /// <summary>Turns kept per user (50 messages).</summary>
    public const int StoredTurns = 25;

    /// <summary>Deletes all but the newest <see cref="StoredTurns"/> turns of <paramref name="userId"/>.</summary>
    public static async Task TrimAsync(IAppDbContext db, Guid userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);

        var oldTurnIds = await db.AssistantTurns
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip(StoredTurns)
            .Select(t => t.Id)
            .ToListAsync(ct);
        await DeleteAsync(db, userId, oldTurnIds, ct);
    }

    /// <summary>
    /// Deletes the given turns of <paramref name="userId"/>, one <c>DELETE ... WHERE Id = @id AND UserId = @u</c> each,
    /// so only those rows are locked (ADR-029). A turn that another request already deleted is 0 rows, not an error.
    /// </summary>
    public static async Task DeleteAsync(
        IAppDbContext db, Guid userId, IEnumerable<Guid> turnIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(turnIds);

        foreach (var id in turnIds)
        {
            await db.AssistantTurns.Where(t => t.Id == id && t.UserId == userId).ExecuteDeleteAsync(ct);
        }
    }
}
