using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.Assistant.SendMessage;

/// <summary>
/// The conversation the model is sent before a new message (SPEC 11.7): the user's last <see cref="Turns"/> stored
/// turns, oldest first, each as one user and one assistant message. The server adds <c>[App: ...]</c> lines for what
/// the model can't know otherwise, so an assistant message is never empty.
/// </summary>
public static class AssistantHistory
{
    /// <summary>Turns sent to the model (20 messages).</summary>
    public const int Turns = 10;

    public const string NotFinished = "[App: this answer was not finished.]";
    public const string NoAnswer = "[App: no answer.]";
    public const string ConfirmedDeleted =
        "[App: the user was asked to confirm deleting a task. It has been deleted.]";
    public const string ConfirmedNotDeleted =
        "[App: the user was asked to confirm deleting a task. It has not been deleted.]";

    /// <summary>The history of <paramref name="userId"/>, without the turn <paramref name="newTurnId"/> itself.</summary>
    public static async Task<IReadOnlyList<ChatMessage>> BuildAsync(
        IAppDbContext db, Guid userId, Guid newTurnId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);

        var turns = await db.AssistantTurns
            .AsNoTracking()
            .Where(t => t.UserId == userId && t.Id != newTurnId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Take(Turns)
            .ToListAsync(ct);
        turns.Reverse();

        // Whether each task the assistant asked to delete still exists: the server looks, the client isn't asked.
        var askedToDelete = turns.Where(t => t.ConfirmTaskId is not null).Select(t => t.ConfirmTaskId!.Value).ToList();
        var stillThere = await db.Tasks
            .AsNoTracking()
            .Where(t => t.UserId == userId && askedToDelete.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync(ct);

        var messages = new List<ChatMessage>(turns.Count * 2);
        foreach (var turn in turns)
        {
            messages.Add(new ChatMessage(ChatRole.User, turn.UserText));
            messages.Add(new ChatMessage(ChatRole.Assistant, AssistantText(turn, stillThere)));
        }

        return messages;
    }

    private static string AssistantText(AssistantTurn turn, List<Guid> stillThere)
    {
        List<string> lines = [];
        if (turn.AssistantText.Length > 0)
        {
            lines.Add(turn.AssistantText);
        }

        if (turn.ActionsDone.Length > 0)
        {
            lines.Add($"[App: done: {turn.ActionsDone.Replace(",", ", ", StringComparison.Ordinal)}]");
        }

        if (turn.ConfirmTaskId is { } taskId)
        {
            lines.Add(stillThere.Contains(taskId) ? ConfirmedNotDeleted : ConfirmedDeleted);
        }

        if (turn.Status != AssistantTurnStatus.Completed)
        {
            lines.Add(NotFinished);
        }

        return lines.Count > 0 ? string.Join('\n', lines) : NoAnswer;
    }
}
