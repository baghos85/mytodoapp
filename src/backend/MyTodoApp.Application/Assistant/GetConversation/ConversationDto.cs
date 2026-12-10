using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.Assistant.GetConversation;

/// <summary>The stored conversation (SPEC 11.4, endpoint 23): <c>{ "turns": [...] }</c>, oldest first, at most 25.</summary>
public sealed record ConversationDto(IReadOnlyList<AssistantTurnDto> Turns);

/// <summary>
/// One stored turn. <see cref="Status"/> is <c>interrupted</c> for a <c>running</c> turn older than two minutes;
/// <see cref="Confirmation"/> is set only on the last turn, while its task still exists and is the user's.
/// </summary>
public sealed record AssistantTurnDto(
    Guid Id,
    Guid ClientMessageId,
    string UserText,
    string AssistantText,
    IReadOnlyList<string> ActionsDone,
    AssistantTurnStatus Status,
    ConfirmationDto? Confirmation,
    DateTime CreatedAt);

/// <summary>The live delete card: <c>{ action: "deleteTask", taskId, summary }</c>, written by the server.</summary>
public sealed record ConfirmationDto(string Action, Guid TaskId, string Summary)
{
    public const string DeleteTask = "deleteTask";
}
