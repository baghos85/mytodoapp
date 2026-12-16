using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.CreateTasks;

/// <summary>
/// Creates several open tasks in one of the current user's lists, all or nothing: every title is checked with the
/// rules of <see cref="TodoTask"/> before anything is added, and all tasks are saved with one <c>SaveChangesAsync</c>
/// in one transaction (<see cref="IAppDbContext.ExecuteInTransactionAsync"/>, because it writes several rows). Each
/// task's owner is the list's owner (ADR-015). Returns the tasks in the order of the titles.
/// </summary>
public sealed class CreateTasksHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateTasksCommand, IReadOnlyList<TaskDto>>
{
    public const string TitlesField = "titles";

    public static readonly string TitleCountMessage = $"Give 1 to {CreateTasksCommand.MaxTitles} titles.";

    /// <exception cref="DomainValidationException">
    /// No titles or more than <see cref="CreateTasksCommand.MaxTitles"/> (<see cref="TitlesField"/>), an invalid title
    /// (<see cref="TitlesField"/>, the message says which one, counting from 1), or an invalid due date or priority.
    /// </exception>
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    /// <exception cref="ConflictException">The list was deleted on another device meanwhile; nothing is saved.</exception>
    public async Task<IReadOnlyList<TaskDto>> HandleAsync(CreateTasksCommand command, CancellationToken ct)
    {
        if (command.Titles is not { Count: >= 1 and <= CreateTasksCommand.MaxTitles })
        {
            throw new DomainValidationException(TitlesField, TitleCountMessage);
        }

        var userId = currentUser.UserId;
        IReadOnlyList<TaskDto> created = [];
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var list = await TargetList.FindAsync(db.TaskLists, userId, command.ListId, token);
                var now = timeProvider.GetUtcNow();
                var tasks = command.Titles
                    .Select((title, index) => Create(list, title, index, command, now))
                    .ToList();

                db.Tasks.AddRange(tasks);
                await db.SaveChangesAsync(token);
                created = tasks.Select(task => task.ToDto(list.Name)).ToList();
            },
            ct);
        return created;
    }

    private static TodoTask Create(TargetList list, string title, int index, CreateTasksCommand command, DateTimeOffset now)
    {
        try
        {
            return TodoTask.Create(list.UserId, list.Id, title, null, command.DueDate, command.Priority, now);
        }
        catch (DomainValidationException exception) when (exception.Field == "title")
        {
            throw new DomainValidationException(TitlesField, $"Title {index + 1}: {exception.Message}");
        }
    }
}
