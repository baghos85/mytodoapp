using MyTodoApp.Application.Common.Time;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// A clock stopped at noon of the fixture's day in its time zone, so "today", "tomorrow" and "Friday" in the system
/// prompt are the same in every run.
/// </summary>
internal sealed class EvalClock(DateOnly today, string timeZone) : TimeProvider
{
    private readonly DateTimeOffset _now = new(
        TimeZoneInfo.ConvertTimeToUtc(
            today.ToDateTime(new TimeOnly(12, 0)), UserTimeZone.Resolve(timeZone)),
        TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;
}
