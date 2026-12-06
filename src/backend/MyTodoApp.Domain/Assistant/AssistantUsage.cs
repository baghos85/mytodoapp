namespace MyTodoApp.Domain.Assistant;

/// <summary>
/// What one user's assistant calls cost in one month, in nano-dollars (1 USD = 1,000,000,000), so nothing is rounded
/// (SPEC 11.3, 11.9). The cost changes only through the budget's checked SQL updates, never through this class.
/// </summary>
public sealed class AssistantUsage
{
    // Used by EF Core when materialising.
    private AssistantUsage()
    {
    }

    private AssistantUsage(Guid userId, DateOnly month)
    {
        UserId = userId;
        Month = month;
    }

    public Guid UserId { get; private set; }

    /// <summary>The first day of the UTC month (<see cref="AssistantMonth"/>).</summary>
    public DateOnly Month { get; private set; }

    public long CostNanoUsd { get; private set; }

    /// <summary>The empty row of <paramref name="userId"/> for the month that contains <paramref name="now"/>.</summary>
    public static AssistantUsage Start(Guid userId, DateTimeOffset now) => new(userId, AssistantMonth.Of(now));
}
