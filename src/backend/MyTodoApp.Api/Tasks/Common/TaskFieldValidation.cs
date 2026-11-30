using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Api.Tasks.Common;

/// <summary>
/// Task field rules shared by the create and update requests (SPEC 4.6, 5.5). <c>dueDate</c> and <c>priority</c> are
/// bound as strings and parsed here, so a malformed date or an unknown priority is a <c>400</c> keyed by the field
/// (<c>errors.dueDate</c>, <c>errors.priority</c>) instead of an anonymous JSON binding error.
/// </summary>
internal static class TaskFieldValidation
{
    public const string TitleMessage = "The title must be between 1 and 200 characters.";
    public const string NotesMessage = "The notes must be at most 2000 characters.";
    public const string DueDateMessage = "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.";
    public const string PriorityMessage = "The priority must be low, medium or high.";

    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Checks the trimmed title length (<c>[Required]</c> rejects missing and blank titles), the trimmed notes length,
    /// the due date format and range, and the priority value. <c>null</c> notes, due date and priority are valid here.
    /// </summary>
    public static IEnumerable<ValidationResult> Validate(
        string? title, string? notes, string? dueDate, string? priority)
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
    }

    /// <summary>Parses a validated due date; <c>null</c> stays <c>null</c> (no due date).</summary>
    public static DateOnly? ParseDueDate(string? dueDate) =>
        dueDate is null
            ? null
            : TryParseDueDate(dueDate, out var date)
                ? date
                : throw new InvalidOperationException("The due date was not validated.");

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
