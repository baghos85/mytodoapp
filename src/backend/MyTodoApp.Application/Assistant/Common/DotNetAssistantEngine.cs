using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The engine on Microsoft.Extensions.AI: system prompt + history + message + tools, streamed (SPEC 11.2).</summary>
public sealed partial class DotNetAssistantEngine(
    IChatClient chatClient,
    TaskTools tools,
    AssistantTurnContext turn,
    TimeProvider timeProvider,
    ILogger<DotNetAssistantEngine> logger) : IAssistantEngine
{
    public const int MaxOutputTokens = 1_000;

    private static readonly ErrorEvent SomethingWentWrong =
        new("Something went wrong", "Anything already done stays done. Please try again.");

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

        await using var updates = chatClient.GetStreamingResponseAsync(messages, options, ct).GetAsyncEnumerator(ct);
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
            catch (Exception exception)
            {
                // Only the type: an exception's message may quote the conversation (SPEC 11.12).
                LogTurnFailed(exception.GetType().Name);
                hasUpdate = false;
                error = SomethingWentWrong;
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Assistant turn failed with {ExceptionType}")]
    private partial void LogTurnFailed(string exceptionType);
}
