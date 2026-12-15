using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using MyTodoApp.Api.Tasks.Common;

namespace MyTodoApp.Api.Tasks.UpdateTask;

/// <summary>
/// Body of <c>PUT /api/v1/tasks/{taskId}</c> (SPEC 4.6 endpoint 13), a full replacement:
/// <c>{ "title": string, "notes": string | null, "dueDate": "YYYY-MM-DD" | null, "priority": "low" | "medium" | "high", "listId": uuid,
/// "dueTime"?: "HH:mm" | null, "durationMinutes"?: integer | null }</c>.
/// Every property except <c>dueTime</c> and <c>durationMinutes</c> must be present; <c>notes</c> and <c>dueDate</c>
/// may be <c>null</c> to clear them. A missing <c>dueTime</c>/<c>durationMinutes</c> keeps the stored value (old
/// clients don't know them), an explicit <c>null</c> clears it, and clears cascade (SPEC 4.6 (13)). A missing property
/// is told apart from an explicit <c>null</c> because the JSON serializer only calls a property's setter when the
/// property is in the body.
/// </summary>
public sealed record UpdateTaskRequest : IValidatableObject
{
    public const string NotesMissingMessage = "The notes field is required (use null to clear it).";
    public const string DueDateMissingMessage = "The dueDate field is required (use null to clear it).";
    public const string ListIdRequiredMessage = "The listId field is required.";

    private readonly string? _notes;
    private readonly string? _dueDate;
    private readonly string? _dueTime;
    private readonly int? _durationMinutes;
    private readonly bool _hasNotes;
    private readonly bool _hasDueDate;
    private readonly bool _hasDueTime;
    private readonly bool _hasDurationMinutes;

    [Required(ErrorMessage = TaskFieldValidation.TitleMessage)]
    public string? Title { get; init; }

    public string? Notes
    {
        get => _notes;
        init
        {
            _notes = value;
            _hasNotes = true;
        }
    }

    public string? DueDate
    {
        get => _dueDate;
        init
        {
            _dueDate = value;
            _hasDueDate = true;
        }
    }

    [Required(ErrorMessage = TaskFieldValidation.PriorityMessage)]
    public string? Priority { get; init; }

    [Required(ErrorMessage = ListIdRequiredMessage)]
    public Guid? ListId { get; init; }

    public string? DueTime
    {
        get => _dueTime;
        init
        {
            _dueTime = value;
            _hasDueTime = true;
        }
    }

    public int? DurationMinutes
    {
        get => _durationMinutes;
        init
        {
            _durationMinutes = value;
            _hasDurationMinutes = true;
        }
    }

    /// <summary><c>true</c> when the body has <c>dueTime</c> (a value or <c>null</c>); <c>false</c> keeps the stored time.</summary>
    [JsonIgnore]
    public bool HasDueTime => _hasDueTime;

    /// <summary><c>true</c> when the body has <c>durationMinutes</c>; <c>false</c> keeps the stored duration.</summary>
    [JsonIgnore]
    public bool HasDurationMinutes => _hasDurationMinutes;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!_hasNotes)
        {
            yield return new ValidationResult(NotesMissingMessage, [nameof(Notes)]);
        }

        if (!_hasDueDate)
        {
            yield return new ValidationResult(DueDateMissingMessage, [nameof(DueDate)]);
        }

        foreach (var result in TaskFieldValidation.Validate(Title, Notes, DueDate, Priority, DueTime, DurationMinutes))
        {
            yield return result;
        }
    }
}
