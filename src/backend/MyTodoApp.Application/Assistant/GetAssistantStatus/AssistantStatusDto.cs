using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.Assistant.GetAssistantStatus;

/// <summary>
/// The assistant's status for one user (SPEC 11.4, endpoint 25). <see cref="UsedPercent"/> is 0 to 100, rounded down,
/// of the user's allowance: never money. <see cref="LimitReached"/> is <c>null</c>, <c>"user"</c> or <c>"app"</c>;
/// <see cref="ResetsAt"/> is the start of the next UTC month. Not allowed: <see cref="NotAvailable"/>.
/// </summary>
public sealed record AssistantStatusDto(bool Available, int UsedPercent, AssistantLimit? LimitReached, DateTime? ResetsAt)
{
    public static readonly AssistantStatusDto NotAvailable = new(false, 0, null, null);
}
