namespace MyTodoApp.Domain.Assistant;

/// <summary>Where an <see cref="AssistantTurn"/> is (SPEC 11.3). Stored as int, serialised as camelCase string.</summary>
public enum AssistantTurnStatus
{
    Running = 1,
    Completed = 2,
    Failed = 3,
    Interrupted = 4,
}
