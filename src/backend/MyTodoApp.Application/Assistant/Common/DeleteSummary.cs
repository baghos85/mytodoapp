using System.Globalization;
using MyTodoApp.Application.Tasks.Common;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The text of the delete card (SPEC 11.5). Written by the server from the stored task, never by the model.</summary>
public static class DeleteSummary
{
    public static string For(TaskDto task)
    {
        ArgumentNullException.ThrowIfNull(task);

        var details = task.DueDate is { } due
            ? $"{task.ListName}, due {due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
            : task.ListName;
        return $"Delete \"{task.Title}\" ({details})?";
    }
}
