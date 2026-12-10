using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.Assistant.GetConversation;

/// <summary>
/// The current user's newest <see cref="AssistantConversation.StoredTurns"/> turns, oldest first (SPEC 11.4,
/// endpoint 23). Needs only sign-in, not access: someone who lost access can still read their chat (SPEC 11.4).
/// </summary>
public sealed class GetConversationHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetConversationQuery, ConversationDto>
{
    public async Task<ConversationDto> HandleAsync(GetConversationQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var stuckBefore = (timeProvider.GetUtcNow() - SendMessageHandler.StuckAfter).UtcDateTime;

        // The newest turns, then reversed: oldest first (CreatedAt, then Id; SPEC 11.3).
        var rows = await db.AssistantTurns
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Take(AssistantConversation.StoredTurns)
            .Select(t => new TurnRow(
                t.Id, t.ClientMessageId, t.UserText, t.AssistantText, t.ActionsDone, t.ConfirmTaskId, t.Status, t.CreatedAt))
            .ToListAsync(ct);
        rows.Reverse();

        // Only the last turn's card is live (SPEC 11.6).
        var confirmation = rows.Count > 0 ? await ConfirmationForAsync(rows[^1].ConfirmTaskId, userId, ct) : null;

        var turns = rows
            .Select((row, index) => new AssistantTurnDto(
                row.Id,
                row.ClientMessageId,
                row.UserText,
                row.AssistantText,
                SplitActions(row.ActionsDone),
                StatusOf(row, stuckBefore),
                index == rows.Count - 1 ? confirmation : null,
                row.CreatedAt))
            .ToList();
        return new ConversationDto(turns);
    }

    // The card, if its task still exists and is the user's. The summary comes from the stored task, never the model.
    private async Task<ConfirmationDto?> ConfirmationForAsync(Guid? taskId, Guid userId, CancellationToken ct)
    {
        if (taskId is null)
        {
            return null;
        }

        var task = await db.Tasks
            .AsNoTracking()
            .Where(t => t.Id == taskId && t.UserId == userId)
            .SelectDto(db.TaskLists.AsNoTracking())
            .SingleOrDefaultAsync(ct);
        return task is null ? null : new ConfirmationDto(ConfirmationDto.DeleteTask, task.Id, DeleteSummary.For(task));
    }

    // A running turn older than SendMessageHandler.StuckAfter counts as crashed (SPEC 11.7).
    private static AssistantTurnStatus StatusOf(TurnRow row, DateTime stuckBefore) =>
        row.Status == AssistantTurnStatus.Running && row.CreatedAt <= stuckBefore
            ? AssistantTurnStatus.Interrupted
            : row.Status;

    private static string[] SplitActions(string actionsDone) =>
        actionsDone.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private sealed record TurnRow(
        Guid Id,
        Guid ClientMessageId,
        string UserText,
        string AssistantText,
        string ActionsDone,
        Guid? ConfirmTaskId,
        AssistantTurnStatus Status,
        DateTime CreatedAt);
}
