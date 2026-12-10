using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The engine on Microsoft.Extensions.AI: system prompt + history + message + tools, streamed (SPEC 11.2).</summary>
public sealed partial class DotNetAssistantEngine(
    IChatClient chatClient,
    TaskTools tools,
    AssistantTurnContext turn,
    ICurrentUser currentUser,
    IOptions<AssistantOptions> assistantOptions,
    TimeProvider timeProvider,
    ILogger<DotNetAssistantEngine> logger) : IAssistantEngine
{
    public const int MaxOutputTokens = 1_000;

    private static readonly ErrorEvent SomethingWentWrong =
        new("Something went wrong", "Anything already done stays done. Please try again.");


    private static readonly ErrorEvent Busy = new("The assistant is busy", "Please try again in a minute.");

    private static readonly ErrorEvent TooMuch = new("That is too much at once", "Clear the conversation or ask for less.");

    private static readonly ErrorEvent TookTooLong =
        new("That took too long", "Anything already done stays done. Please try again.");

    public async IAsyncEnumerable<AssistantEvent> RunAsync(
        IReadOnlyList<ChatMessage> history, string message, [EnumeratorCancellation] CancellationToken ct)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, AssistantSystemPrompt.Create(timeProvider, turn.TimeZone)),
            .. history,
            new(ChatRole.User, message),
        ];
        var options = new ChatOptions
        {
            Tools = tools.CreateAITools(),
            MaxOutputTokens = MaxOutputTokens,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None },
        };

        // Whose budget every model call of this turn uses; the budget client removes it before the model (SPEC 11.9).
        AssistantChatOptions.SetUserId(options, currentUser.UserId);

        // The turn's time limit (SPEC 11.7): it cancels the model call, like Stop does, but ends with an error event.
        var timeLimit = TimeSpan.FromSeconds(assistantOptions.Value.TurnTimeoutSeconds);
        using var timeLimitReached = new CancellationTokenSource(timeLimit, timeProvider);
        using var stopOrTimeLimit = CancellationTokenSource.CreateLinkedTokenSource(ct, timeLimitReached.Token);

        await using var updates = chatClient
            .GetStreamingResponseAsync(messages, options, stopOrTimeLimit.Token)
            .GetAsyncEnumerator(stopOrTimeLimit.Token);

        while (true)
        {
            // C# allows no "yield return" inside a try that has a catch: so wait for the next update in the try,
            // and yield after it (SPEC 11.7).
            bool hasUpdate;
            ErrorEvent? error = null;
            try
            {
                hasUpdate = await updates.MoveNextAsync();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The user left or pressed Stop: nobody is listening any more.
                throw;
            }
            catch (OperationCanceledException) when (timeLimitReached.IsCancellationRequested)
            {
                LogTimeLimitReached(timeLimit.TotalSeconds);
                hasUpdate = false;
                error = TookTooLong;
            }
            catch (Exception exception)
            {
                hasUpdate = false;
                error = ToErrorEvent(exception);
            }

            // The tools ran while we waited: their events come first, also when the turn failed afterwards.
            while (turn.Events.TryDequeue(out var toolEvent))
            {
                yield return toolEvent;
            }

            if (error is not null)
            {
                yield return error;
                yield break;
            }

            if (!hasUpdate)
            {
                yield break;
            }

            var text = updates.Current.Text;
            if (text.Length > 0)
            {
                yield return new TextDeltaEvent(text);
            }
        }
    }

    // The fixed texts of SPEC 11.5: never an exception's message, except our own limit text (SPEC 11.9).
    private ErrorEvent ToErrorEvent(Exception exception)
    {
        switch (exception)
        {
            case AssistantLimitReachedException limit:
                LogTurnEnded(nameof(AssistantLimitReachedException));
                return new ErrorEvent("Monthly limit reached", limit.Message);
            case AssistantBusyException:
                LogTurnEnded(nameof(AssistantBusyException));
                return Busy;
            case AssistantInputTooLargeException:
                LogTurnEnded(nameof(AssistantInputTooLargeException));
                return TooMuch;
            default:
                // Only the type: an exception's message may quote the conversation (SPEC 11.12).
                LogTurnFailed(exception.GetType().Name);
                return SomethingWentWrong;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Assistant turn failed with {ExceptionType}")]
    private partial void LogTurnFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Assistant turn stopped by the time limit of {Seconds} s")]
    private partial void LogTimeLimitReached(double seconds);

    // Expected endings, not bugs: no error log.
    [LoggerMessage(Level = LogLevel.Information, Message = "Assistant turn ended with {ExceptionType}")]
    private partial void LogTurnEnded(string exceptionType);
}
