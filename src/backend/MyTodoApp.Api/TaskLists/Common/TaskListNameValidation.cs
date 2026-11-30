using System.ComponentModel.DataAnnotations;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Api.TaskLists.Common;

/// <summary>
/// The list name rule shared by the create and rename requests (SPEC 5.5): required, 1 to 100 characters after
/// trimming. <c>[Required]</c> rejects missing, empty and whitespace-only names; <see cref="Validate"/> checks the
/// trimmed length (a name with surrounding spaces may be longer than 100 characters before trimming).
/// </summary>
internal static class TaskListNameValidation
{
    public const string LengthMessage = "The name must be between 1 and 100 characters.";

    public static IEnumerable<ValidationResult> Validate(string? name, string memberName)
    {
        if (name is not null && name.Trim().Length > TaskList.NameMaxLength)
        {
            yield return new ValidationResult(LengthMessage, [memberName]);
        }
    }
}
