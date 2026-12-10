using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Common.Time;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Assistant.SendMessage;

/// <summary>
/// Sends one message to the assistant (SPEC 11.4, 11.7). <see cref="HandleAsync"/> runs every check and stores the
/// new turn as <c>Running</c> before the stream starts, so a failed check is a normal error response; the returned
/// stream then runs the turn, passes every event on, and always stores the result.
/// </summary>
public sealed partial class SendMessageHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IAssistantAccess access,
    IAssistantEngine engine,
    AssistantTurnContext turnContext,
    TimeProvider timeProvider,
    ILogger<SendMessageHandler> logger)
    : ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>
{
    public const string NotAvailableMessage = "The assistant is not available for your account.";
    public const string AlreadySentMessage = "This message was already sent.";
    public const string StillAnsweringMessage = "The assistant is still answering.";

    /// <summary>A running turn older than this counts as crashed (SPEC 11.7).</summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(2);

    /// <exception cref="DomainValidationException">The time zone is unknown, or the message is blank or too long.</exception>
    /// <exception cref="ForbiddenException">The user may not use the assistant.</exception>
    /// <exception cref="ConflictException">The message was already sent, or another turn is still running.</exception>
    /// <exception cref="AssistantLimitReachedException">A monthly limit is used up.</exception>
    public async Task<IAsyncEnumerable<AssistantEvent>> HandleAsync(SendMessageCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var userId = currentUser.UserId;
        var now = timeProvider.GetUtcNow();

        // The checks, in the order of SPEC 11.4.
        UserTimeZone.Resolve(command.TimeZone);

        if (!access.IsAllowed(userId))
        {
            throw new ForbiddenException(NotAvailableMessage);
        }

        if (await db.AssistantTurns.AnyAsync(
                t => t.UserId == userId && t.ClientMessageId == command.ClientMessageId, ct))
        {
            throw new ConflictException(AlreadySentMessage);
        }

        await ReleaseOrRejectRunningTurnAsync(userId, now, ct);
        await RejectUsedUpLimitAsync(userId, now, ct);

        // Stored in its own single-row save: a parallel second send hits the unique index (409), a deleted account
        // the foreign key (401), both translated by the context.
        var turn = AssistantTurn.Start(userId, command.ClientMessageId, command.Message, now);
        db.AssistantTurns.Add(turn);
        await db.SaveChangesAsync(ct);

        IReadOnlyList<ChatMessage> history;
        try
        {
            await TrimAsync(userId, ct);
            history = await AssistantHistory.BuildAsync(db, userId, turn.Id, ct);
        }
        catch
        {
            // No stream will run, so nothing else would end this turn: end it now, or it would block sending for
            // 2 minutes (until it counts as stuck).
            await SaveAsync(turn, new StringBuilder(), AssistantTurnStatus.Interrupted);
            throw;
        }

        turnContext.TimeZone = command.TimeZone;
        return RunTurnAsync(turn, history, ct);
    }

    /// <summary>
    /// The turn itself. Ends with exactly one <c>done</c> or one <c>error</c>, unless it is cancelled (nobody is
    /// listening any more). Whatever happens, the turn is stored at the end: Completed, Failed or Interrupted, with the
    /// text so far and the actions that were done.
    /// </summary>
    private async IAsyncEnumerable<AssistantEvent> RunTurnAsync(
        AssistantTurn turn, IReadOnlyList<ChatMessage> history, [EnumeratorCancellation] CancellationToken ct)
    {
        var answer = new StringBuilder();

        // Until the engine finishes: a cancelled or broken stream ends as Interrupted.
        var status = AssistantTurnStatus.Interrupted;
        var stored = false;
        try
        {
            await foreach (var assistantEvent in engine.RunAsync(history, turn.UserText, ct))
            {
                switch (assistantEvent)
                {
                    case TextDeltaEvent text:
                        answer.Append(text.Text);
                        break;
                    case ErrorEvent:
                        status = AssistantTurnStatus.Failed;
                        break;
                    case DataChangedEvent:
                        // Something was written: record it now, so a crash later can't lose it.
                        await SaveAsync(turn, answer, finalStatus: null);
                        break;
                }

                yield return assistantEvent;
            }

            if (status != AssistantTurnStatus.Failed)
            {
                status = AssistantTurnStatus.Completed;
            }
        }
        finally
        {
            stored = await SaveAsync(turn, answer, status);
        }

        // "done" means "stored" (SPEC 11.5). If the final save failed, the stream ends with neither done nor error, and
        // the client loads the conversation, as after a lost connection.
        if (status == AssistantTurnStatus.Completed && stored)
        {
            yield return new DoneEvent(turn.Id);
        }
    }

    /// <summary>
    /// Records the answer so far and, at the end, the status. Never cancelled: a write that happened must be recorded.
    /// A failure is logged. Returns whether the turn is settled: saved, or its row is gone (account deleted, or cleared
    /// after the 2-minute mark), which is ignored.
    /// </summary>
    private async Task<bool> SaveAsync(AssistantTurn turn, StringBuilder answer, AssistantTurnStatus? finalStatus)
    {
        try
        {
            turn.Record(answer.ToString(), turnContext.ActionsDone, turnContext.ConfirmTaskId);
            if (finalStatus is { } status)
            {
                turn.Finish(status);
            }

            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // 0 rows: the turn is gone.
            LogSaveFailed(exception, turn.Id);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSaveFailed(exception, turn.Id);
            return false;
        }
    }

    // At most one turn at a time. A running turn older than StuckAfter is released as Interrupted, in its own step.
    private async Task ReleaseOrRejectRunningTurnAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var running = await db.AssistantTurns
            .AsNoTracking()
            .Where(t => t.UserId == userId && t.Status == AssistantTurnStatus.Running)
            .Select(t => new { t.Id, t.CreatedAt })
            .SingleOrDefaultAsync(ct);
        if (running is null)
        {
            return;
        }

        if (running.CreatedAt > (now - StuckAfter).UtcDateTime)
        {
            throw new ConflictException(StillAnsweringMessage);
        }

        // One UPDATE that is 0 rows, not an error, if the turn was cleared or finished meanwhile: then it no longer
        // blocks either.
        await db.AssistantTurns
            .Where(t => t.Id == running.Id && t.Status == AssistantTurnStatus.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, AssistantTurnStatus.Interrupted), ct);
    }

    // "Used >= limit" for the user, then for the app (SPEC 11.9). A smaller remainder is found when reserving.
    private async Task RejectUsedUpLimitAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var month = AssistantMonth.Of(now);
        var limits = access.LimitsFor(userId);

        var userUsed = await db.AssistantUsage
            .Where(u => u.UserId == userId && u.Month == month)
            .Select(u => u.CostNanoUsd)
            .SingleOrDefaultAsync(ct);
        if (userUsed >= limits.UserNanoUsd)
        {
            throw new AssistantLimitReachedException(AssistantLimit.User, month);
        }

        var appUsed = await db.AssistantAppUsage
            .Where(a => a.Month == month)
            .Select(a => a.CostNanoUsd)
            .SingleOrDefaultAsync(ct);
        if (appUsed >= limits.AppNanoUsd)
        {
            throw new AssistantLimitReachedException(AssistantLimit.App, month);
        }
    }

    // Keep the newest 25 turns. A failure is only logged: the next turn trims again (SPEC 11.7).
    private async Task TrimAsync(Guid userId, CancellationToken ct)
    {
        try
        {
            await AssistantConversation.TrimAsync(db, userId, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            LogTrimFailed(exception, userId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saving assistant turn {TurnId} failed")]
    private partial void LogSaveFailed(Exception exception, Guid turnId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trimming the assistant conversation of user {UserId} failed")]
    private partial void LogTrimFailed(Exception exception, Guid userId);
}
