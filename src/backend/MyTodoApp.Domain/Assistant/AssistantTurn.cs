using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.Assistant;

/// <summary>
/// One user message and its answer (SPEC 11.3). There is one conversation per user: the conversation is the user's
/// turns, ordered by <see cref="CreatedAt"/>, then <see cref="Id"/>.
/// </summary>
public sealed class AssistantTurn
{
    public const int UserTextMaxLength = 2000;
    public const int AssistantTextMaxLength = 4000;
    public const int ActionsDoneMaxLength = 200;

    // Used by EF Core when materialising; it sets the properties through their private setters.
    private AssistantTurn()
    {
        UserText = string.Empty;
        AssistantText = string.Empty;
        ActionsDone = string.Empty;
    }

    private AssistantTurn(Guid userId, Guid clientMessageId, string userText, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        ClientMessageId = clientMessageId;
        UserText = userText;
        AssistantText = string.Empty;
        ActionsDone = string.Empty;
        Status = AssistantTurnStatus.Running;
        CreatedAt = now.UtcDateTime;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>Made by the client once per message, so a resend is recognised (SPEC 11.7).</summary>
    public Guid ClientMessageId { get; private set; }

    public string UserText { get; private set; }

    public string AssistantText { get; private set; }

    /// <summary>Comma-separated names of the write tools that succeeded, e.g. <c>create_task,create_task</c>.</summary>
    public string ActionsDone { get; private set; }

    /// <summary>The task the assistant asked to delete. A plain id, not a foreign key: the task may be gone.</summary>
    public Guid? ConfirmTaskId { get; private set; }

    public AssistantTurnStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>Starts a turn: the user's message, trimmed, with no answer yet.</summary>
    /// <exception cref="DomainValidationException">The message is blank or longer than 2000 characters.</exception>
    public static AssistantTurn Start(Guid userId, Guid clientMessageId, string userText, DateTimeOffset now) =>
        new(userId, clientMessageId, Text.Required(userText, UserTextMaxLength, "message"), now);

    /// <summary>
    /// Stores what the turn has produced so far (SPEC 11.7): the answer (a longer one is cut with "…"), the write
    /// tools that succeeded, and the task the user was asked about. Called after each change and at the end.
    /// </summary>
    public void Record(string assistantText, IReadOnlyList<string> actionsDone, Guid? confirmTaskId)
    {
        ArgumentNullException.ThrowIfNull(assistantText);
        ArgumentNullException.ThrowIfNull(actionsDone);

        AssistantText = Shorten(assistantText);
        ActionsDone = string.Join(',', actionsDone);
        ConfirmTaskId = confirmTaskId;
    }

    /// <summary>Ends the turn as <see cref="AssistantTurnStatus.Completed"/>, Failed or Interrupted.</summary>
    public void Finish(AssistantTurnStatus status)
    {
        if (status is AssistantTurnStatus.Running || !Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "A turn ends as completed, failed or interrupted.");
        }

        Status = status;
    }

    private static string Shorten(string text)
    {
        if (text.Length <= AssistantTextMaxLength)
        {
            return text;
        }

        // Keep room for "…", and never cut between the two halves of an emoji.
        var end = AssistantTextMaxLength - 1;
        if (char.IsHighSurrogate(text[end - 1]))
        {
            end--;
        }

        return string.Concat(text.AsSpan(0, end), "…");
    }
}
