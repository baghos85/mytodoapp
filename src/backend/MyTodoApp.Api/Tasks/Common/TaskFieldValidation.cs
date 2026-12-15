using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Api.Tasks.Common;

/// <summary>
/// Task field rules shared by the create and update requests (SPEC 4.6, 5.5). <c>dueDate</c> and <c>priority</c> are
/// bound as strings and parsed here, so a malformed date or an unknown priority is a <c>400</c> keyed by the field
/// (<c>errors.dueDate</c>, <c>errors.priority</c>) instead of an anonymous JSON binding error. <c>dueTime</c> too
/// (<c>"HH:mm"</c>, <c>errors.dueTime</c>). The rules between fields (a time needs a date, a duration needs a time) are
/// the domain's, because on update they depend on the stored task (SPEC 4.6 (13)).
/// </summary>
internal static class TaskFieldValidation
{
    public const string TitleMessage = "The title must be between 1 and 200 characters.";
    public const string NotesMessage = "The notes must be at most 2000 characters.";
    public const string DueDateMessage = "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.";
    public const string PriorityMessage = "The priority must be low, medium or high.";
    public const string DueTimeMessage = TodoTask.DueTimeFormatMessage;
    public const string DurationMessage = TodoTask.DurationRangeMessage;

    private const string DateFormat = "yyyy-MM-dd";
    private const string TimeFormat = "HH:mm";

    /// <summary>
    /// Checks the trimmed title length (<c>[Required]</c> rejects missing and blank titles), the trimmed notes length,
    /// the due date format and range, the priority value, the due time format and the duration range. <c>null</c>
    /// notes, due date, priority, due time and duration are valid here.
    /// </summary>
    public static IEnumerable<ValidationResult> Validate(
        string? title, string? notes, string? dueDate, string? priority, string? dueTime, int? durationMinutes)
    {
        if (title is not null && title.Trim().Length > TodoTask.TitleMaxLength)
        {
            yield return new ValidationResult(TitleMessage, ["Title"]);
        }

        if (notes is not null && notes.Trim().Length > TodoTask.NotesMaxLength)
        {
            yield return new ValidationResult(NotesMessage, ["Notes"]);
        }

        if (dueDate is not null && !TryParseDueDate(dueDate, out _))
        {
            yield return new ValidationResult(DueDateMessage, ["DueDate"]);
        }

        if (priority is not null && !TryParsePriority(priority, out _))
        {
            yield return new ValidationResult(PriorityMessage, ["Priority"]);
        }

        if (dueTime is not null && !TryParseDueTime(dueTime, out _))
        {
            yield return new ValidationResult(DueTimeMessage, ["DueTime"]);
        }

        if (durationMinutes is < TodoTask.MinDurationMinutes or > TodoTask.MaxDurationMinutes)
        {
            yield return new ValidationResult(DurationMessage, ["DurationMinutes"]);
        }
    }

    /// <summary>Parses a validated due date; <c>null</c> stays <c>null</c> (no due date).</summary>
    public static DateOnly? ParseDueDate(string? dueDate) =>
        dueDate is null
            ? null
            : TryParseDueDate(dueDate, out var date)
                ? date
                : throw new InvalidOperationException("The due date was not validated.");

    /// <summary>Parses a validated due time; <c>null</c> stays <c>null</c> (no time).</summary>
    public static TimeOnly? ParseDueTime(string? dueTime) =>
        dueTime is null
            ? null
            : TryParseDueTime(dueTime, out var time)
                ? time
                : throw new InvalidOperationException("The due time was not validated.");

    /// <summary>Parses a validated priority; <c>null</c> becomes <paramref name="defaultPriority"/>.</summary>
    public static TaskPriority ParsePriority(string? priority, TaskPriority defaultPriority) =>
        priority is null
            ? defaultPriority
            : TryParsePriority(priority, out var value)
                ? value
                : throw new InvalidOperationException("The priority was not validated.");

    private static bool TryParseDueDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        && date >= TodoTask.MinDueDate
        && date <= TodoTask.MaxDueDate;

    // Exactly two-digit hours and minutes, 00:00 to 23:59: no seconds, no "9:30", no surrounding whitespace.
    private static bool TryParseDueTime(string value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
        && value.Length == TimeFormat.Length;

    // Exactly the names in the JSON contract ("low", "medium", "high"; case-sensitive, ADR-026), never numbers.
    private static bool TryParsePriority(string value, out TaskPriority priority)
    {
        priority = value switch
        {
            "low" => TaskPriority.Low,
            "medium" => TaskPriority.Medium,
            "high" => TaskPriority.High,
            _ => 0,
        };
        return priority != 0;
    }
}
