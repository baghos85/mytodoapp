using System.ComponentModel.DataAnnotations;
using MyTodoApp.Api.TaskLists.Common;

namespace MyTodoApp.Api.TaskLists.RenameTaskList;

/// <summary>Body of <c>PUT /api/v1/task-lists/{listId}</c> (SPEC 4.5 endpoint 8): <c>{ "name": string }</c>.</summary>
public sealed record RenameTaskListRequest(
    [property: Required(ErrorMessage = TaskListNameValidation.LengthMessage)] string? Name) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TaskListNameValidation.Validate(Name, nameof(Name));
}
