using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

/// <summary>Arrange / assert helpers for the conversation handler tests; each uses its own context.</summary>
internal static class AssistantTurnTestData
{
    /// <summary>
    /// Adds a turn created <paramref name="minutesAgo"/> before the database's current time, with the given answer,
    /// actions and card, ended as <paramref name="status"/> (left running for <see cref="AssistantTurnStatus.Running"/>).
    /// </summary>
    public static async Task<AssistantTurn> AddTurnAsync(
        this SqliteTestDatabase database,
        Guid userId,
        CancellationToken ct,
        AssistantTurnStatus status = AssistantTurnStatus.Completed,
        double minutesAgo = 0,
        string userText = "Hi",
        string assistantText = "Hello",
        IReadOnlyList<string>? actionsDone = null,
        Guid? confirmTaskId = null)
    {
        var turn = AssistantTurn.Start(
            userId, Guid.CreateVersion7(), userText, database.Time.GetUtcNow().AddMinutes(-minutesAgo));
        turn.Record(assistantText, actionsDone ?? [], confirmTaskId);
        if (status != AssistantTurnStatus.Running)
        {
            turn.Finish(status);
        }

        await using var context = database.CreateContext();
        context.AssistantTurns.Add(turn);
        await context.SaveChangesAsync(ct);
        return turn;
    }

    /// <summary>The ids of the user's stored turns, oldest first (read with a fresh context).</summary>
    public static async Task<List<Guid>> TurnIdsOfAsync(this SqliteTestDatabase database, Guid userId, CancellationToken ct)
    {
        await using var context = database.CreateContext();
        return await context.AssistantTurns
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t => t.Id)
            .ToListAsync(ct);
    }
}
