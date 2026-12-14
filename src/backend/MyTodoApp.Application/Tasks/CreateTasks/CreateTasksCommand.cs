using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.CreateTasks;

/// <summary>
/// Creates 1 to <see cref="MaxTitles"/> open tasks in one of the signed-in user's lists at once, all or nothing (no
/// endpoint; used by the assistant, SPEC 11.6). <see cref="ListId"/> <c>null</c> means the Inbox. The due date and
/// priority apply to every title; there are no notes. Titles are trimmed, as in <c>CreateTask</c>.
/// </summary>
public sealed record CreateTasksCommand(
    IReadOnlyList<string> Titles,
    Guid? ListId = null,
    DateOnly? DueDate = null,
    TaskPriority Priority = TaskPriority.Medium)
{
    public const int MaxTitles = 20;
}
