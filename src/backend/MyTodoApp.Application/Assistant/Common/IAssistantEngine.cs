using Microsoft.Extensions.AI;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// Runs one turn of the assistant (SPEC 11.2, 11.7) and yields what the chat screen is told. A failure becomes one
/// <see cref="ErrorEvent"/> at the end; only cancellation (the user left) is thrown.
/// </summary>
public interface IAssistantEngine
{
    IAsyncEnumerable<AssistantEvent> RunAsync(IReadOnlyList<ChatMessage> history, string message, CancellationToken ct);
}
