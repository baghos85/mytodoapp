namespace MyTodoApp.Domain.Assistant;

/// <summary>
/// What all users' assistant calls cost in one month, in nano-dollars (SPEC 11.3, 11.9). No user data, so it stays
/// when an account is deleted. The cost changes only through the budget's checked SQL updates.
/// </summary>
public sealed class AssistantAppUsage
{
    // Used by EF Core when materialising.
    private AssistantAppUsage()
    {
    }

    private AssistantAppUsage(DateOnly month) => Month = month;

    /// <summary>The first day of the UTC month (<see cref="AssistantMonth"/>).</summary>
    public DateOnly Month { get; private set; }

    public long CostNanoUsd { get; private set; }

    /// <summary>The empty row for the month that contains <paramref name="now"/>.</summary>
    public static AssistantAppUsage Start(DateTimeOffset now) => new(AssistantMonth.Of(now));
}
