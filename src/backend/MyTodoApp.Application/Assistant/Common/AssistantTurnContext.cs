namespace MyTodoApp.Application.Assistant.Common;

/// <summary>What happens during one turn (one user message and its answer). One instance per request.</summary>
public sealed class AssistantTurnContext
{
    /// <summary>The user's time zone (IANA id) from the request. It decides what "today" means.</summary>
    public string? TimeZone { get; set; }

    /// <summary>How many tools the model has asked for in this turn.</summary>
    public int ToolCalls { get; set; }

    public Queue<AssistantEvent> Events { get; } = new();

    /// <summary>
    /// Names of the write tools that succeeded, in order (stored as ActionsDone); a tool with a count as
    /// <c>name:count</c>, e.g. <c>create_tasks:10</c>.
    /// </summary>
    public List<string> ActionsDone { get; } = [];

    public Guid? ConfirmTaskId { get; set; }


}
