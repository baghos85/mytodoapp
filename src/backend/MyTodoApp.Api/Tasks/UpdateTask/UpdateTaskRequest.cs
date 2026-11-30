using System.ComponentModel.DataAnnotations;
using MyTodoApp.Api.Tasks.Common;

namespace MyTodoApp.Api.Tasks.UpdateTask;

/// <summary>
/// Body of <c>PUT /api/v1/tasks/{taskId}</c> (SPEC 4.6 endpoint 13), a full replacement:
/// <c>{ "title": string, "notes": string | null, "dueDate": "YYYY-MM-DD" | null, "priority": "low" | "medium" | "high", "listId": uuid }</c>.
/// Every property must be present; <c>notes</c> and <c>dueDate</c> may be <c>null</c> to clear them. A missing
/// <c>notes</c>/<c>dueDate</c> is told apart from an explicit <c>null</c> because the JSON serializer only calls a
/// property's setter when the property is in the body.
/// </summary>
public sealed record UpdateTaskRequest : IValidatableObject
{
    public const string NotesMissingMessage = "The notes field is required (use null to clear it).";
    public const string DueDateMissingMessage = "The dueDate field is required (use null to clear it).";
    public const string ListIdRequiredMessage = "The listId field is required.";

    private readonly string? _notes;
    private readonly string? _dueDate;
    private readonly bool _hasNotes;
    private readonly bool _hasDueDate;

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

        foreach (var result in TaskFieldValidation.Validate(Title, Notes, DueDate, Priority))
        {
            yield return result;
        }
    }
}
