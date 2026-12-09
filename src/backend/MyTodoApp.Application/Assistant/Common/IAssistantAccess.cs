namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// Who may use the assistant, and with which limits (SPEC 11.9, 11.11). The one place where an own limit for the owner
/// or paid plans can be added later.
/// </summary>
public interface IAssistantAccess
{
    /// <summary>Whether <paramref name="userId"/> may use the assistant. Nobody, unless configured.</summary>
    bool IsAllowed(Guid userId);

    /// <summary>The monthly limits for <paramref name="userId"/>.</summary>
    AssistantLimits LimitsFor(Guid userId);
}
