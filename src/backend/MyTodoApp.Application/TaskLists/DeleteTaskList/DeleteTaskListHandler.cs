using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.TaskLists.DeleteTaskList;

/// <summary>
/// Deletes one of the current user's lists and its tasks in one <c>SaveChanges</c> (one transaction). The tasks are
/// deleted explicitly by primary key, not by a database cascade (SPEC 10.4, ADR-029), so only the deleted rows are
/// locked. The Inbox can't be deleted.
/// </summary>
public sealed class DeleteTaskListHandler(IAppDbContext db, ICurrentUser currentUser)
    : ICommandHandler<DeleteTaskListCommand>
{
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    /// <exception cref="ConflictException">The list is the Inbox.</exception>
    public async Task HandleAsync(DeleteTaskListCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var list = await db.TaskLists.SingleOrDefaultAsync(l => l.Id == command.ListId && l.UserId == userId, ct)
            ?? throw new TaskListNotFoundException();

        list.EnsureCanBeDeleted();

        // EF deletes the tasks before the list (they depend on it).
        db.Tasks.RemoveRange(
            await db.Tasks.Where(t => t.ListId == list.Id && t.UserId == userId).ToListAsync(ct));
        db.TaskLists.Remove(list);
        await db.SaveChangesAsync(ct);
    }
}
