using System.ComponentModel.DataAnnotations;
using MyTodoApp.Api.Tasks.Common;

namespace MyTodoApp.Api.Tasks.CreateTask;

/// <summary>
/// Body of <c>POST /api/v1/task-lists/{listId}/tasks</c> (SPEC 4.6 endpoint 11):
/// <c>{ "title": string, "notes"?: string | null, "dueDate"?: "YYYY-MM-DD" | null, "priority"?: "low" | "medium" | "high" }</c>.
/// <c>priority</c> defaults to <c>medium</c>.
/// </summary>
public sealed record CreateTaskRequest(
    [property: Required(ErrorMessage = TaskFieldValidation.TitleMessage)] string? Title,
    string? Notes,
    string? DueDate,
    string? Priority) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TaskFieldValidation.Validate(Title, Notes, DueDate, Priority);
}
