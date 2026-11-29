namespace MyTodoApp.Application.Common.Time;

public static class TimeProviderExtensions
{
    /// <summary>
    /// The current date in <paramref name="timeZone"/> (SPEC 5.1): <c>now</c> from <paramref name="timeProvider"/>,
    /// converted to that zone. The day changes at local midnight; DST is handled by the conversion.
    /// </summary>
    public static DateOnly GetToday(this TimeProvider timeProvider, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(timeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
    }
}
