namespace MyTodoApp.Domain.Assistant;

/// <summary>
/// The budget month (SPEC 11.9): the UTC calendar month, stored as its first day. It resets on the 1st at 00:00 UTC.
/// </summary>
public static class AssistantMonth
{
    /// <summary>The first day of the UTC month that contains <paramref name="now"/>.</summary>
    public static DateOnly Of(DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        return new DateOnly(utc.Year, utc.Month, 1);
    }

    /// <summary>The day the allowance of <paramref name="month"/> resets: the first day of the next month.</summary>
    public static DateOnly NextReset(DateOnly month) => new DateOnly(month.Year, month.Month, 1).AddMonths(1);
}
