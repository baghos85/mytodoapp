namespace MyTodoApp.Domain.Assistant;

/// <summary>Which monthly limit was reached (SPEC 11.9).</summary>
public enum AssistantLimit
{
    /// <summary>The user's own allowance.</summary>
    User = 1,

    /// <summary>The limit for all users together.</summary>
    App = 2,
}
