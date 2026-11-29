using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.TaskLists.RenameTaskList;

/// <summary>
/// Renames one of the current user's lists. The Inbox can't be renamed. The new name must not be used by another of
/// the user's lists (after trimming; case-insensitive through the database collation, SPEC 10.4), so renaming a list
/// to its own name in another casing succeeds.
/// </summary>
public sealed class RenameTaskListHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RenameTaskListCommand>
{
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    /// <exception cref="ConflictException">The list is the Inbox, or another list already has this name.</exception>
    /// <exception cref="DomainValidationException">The name is blank or too long after trimming.</exception>
    public async Task HandleAsync(RenameTaskListCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var list = await db.TaskLists.SingleOrDefaultAsync(l => l.Id == command.ListId && l.UserId == userId, ct)
            ?? throw new TaskListNotFoundException();

        // Inbox guard and trimming first (domain); nothing is saved if a check below fails.
        list.Rename(command.Name, timeProvider.GetUtcNow());

        var name = list.Name;
        if (await db.TaskLists.AnyAsync(l => l.UserId == userId && l.Id != list.Id && l.Name == name, ct))
        {
            throw new ConflictException(TaskList.DuplicateNameMessage);
        }

        await db.SaveChangesAsync(ct);
    }
}
