using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Assistant.ClearConversation;

/// <summary>
/// Deletes the current user's turns (SPEC 11.4, endpoint 24), also when there are none. Usage is not reset. Needs only
/// sign-in, not access: someone who lost access can still erase their chat (SPEC 11.4).
/// </summary>
public sealed class ClearConversationHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ClearConversationCommand>
{
    /// <exception cref="ConflictException">A turn is still running and not older than two minutes.</exception>
    public async Task HandleAsync(ClearConversationCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var stuckBefore = (timeProvider.GetUtcNow() - SendMessageHandler.StuckAfter).UtcDateTime;

        var turns = await db.AssistantTurns
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .Select(t => new { t.Id, t.Status, t.CreatedAt })
            .ToListAsync(ct);

        // A running turn older than two minutes counts as crashed (SPEC 11.7) and is cleared with the rest.
        if (turns.Any(t => t.Status == AssistantTurnStatus.Running && t.CreatedAt > stuckBefore))
        {
            throw new ConflictException(SendMessageHandler.StillAnsweringMessage);
        }

        // One DELETE per row, so only these rows are locked (ADR-029); a row already gone is not an error.
        await AssistantConversation.DeleteAsync(db, userId, turns.Select(t => t.Id), ct);
    }
}
