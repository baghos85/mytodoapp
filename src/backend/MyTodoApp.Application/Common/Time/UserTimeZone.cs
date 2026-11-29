using System.Diagnostics.CodeAnalysis;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Common.Time;

/// <summary>
/// The user's time zone from the <c>timeZone</c> query parameter of the Today and Upcoming views (SPEC 4.7, 10.3):
/// an IANA id such as <c>Europe/Paris</c>, resolved with <see cref="TimeZoneInfo.TryFindSystemTimeZoneById"/>.
/// </summary>
public static class UserTimeZone
{
    public const string Field = "timeZone";
    public const string InvalidMessage = "The time zone is missing or unknown.";

    /// <summary>
    /// Resolves <paramref name="timeZoneId"/>; <c>false</c> if it is <c>null</c>, empty, whitespace or not a time zone
    /// known to the system.
    /// </summary>
    public static bool TryResolve(string? timeZoneId, [NotNullWhen(true)] out TimeZoneInfo? timeZone)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            timeZone = null;
            return false;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out timeZone);
    }

    /// <summary>Resolves <paramref name="timeZoneId"/> like <see cref="TryResolve"/>, or throws.</summary>
    /// <exception cref="DomainValidationException">The time zone is missing or unknown (<c>errors.timeZone</c>).</exception>
    public static TimeZoneInfo Resolve(string? timeZoneId) =>
        TryResolve(timeZoneId, out var timeZone)
            ? timeZone
            : throw new DomainValidationException(Field, InvalidMessage);
}
