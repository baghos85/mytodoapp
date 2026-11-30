using System.ComponentModel.DataAnnotations;
using MyTodoApp.Api.TaskLists.Common;

namespace MyTodoApp.Api.TaskLists.CreateTaskList;

/// <summary>Body of <c>POST /api/v1/task-lists</c> (SPEC 4.5 endpoint 7): <c>{ "name": string }</c>.</summary>
public sealed record CreateTaskListRequest(
    [property: Required(ErrorMessage = TaskListNameValidation.LengthMessage)] string? Name) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TaskListNameValidation.Validate(Name, nameof(Name));
}
