using System.Globalization;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.Assistant;

/// <summary>
/// A monthly assistant limit is used up (SPEC 11.2, 11.9). Before the stream it is a <c>429</c> with
/// <c>code</c> <c>userLimit</c> or <c>appLimit</c> and <c>resetsAt</c>; during the stream an <c>error</c> event.
/// </summary>
public sealed class AssistantLimitReachedException(AssistantLimit limit, DateOnly month)
    : DomainException(MessageFor(limit, month))
{
    public AssistantLimit Limit { get; } = limit;

    /// <summary>When the limit resets: the first moment of the next UTC month.</summary>
    public DateTimeOffset ResetsAt { get; } =
        new(AssistantMonth.NextReset(month).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static string MessageFor(AssistantLimit limit, DateOnly month)
    {
        var reset = AssistantMonth.NextReset(month).ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        return limit switch
        {
            AssistantLimit.User =>
                $"You have used your assistant allowance for this month. It resets on {reset} (UTC).",
            AssistantLimit.App =>
                $"The assistant has reached this month's limit for all users. It resets on {reset} (UTC).",
            _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "Unknown assistant limit."),
        };
    }
}
