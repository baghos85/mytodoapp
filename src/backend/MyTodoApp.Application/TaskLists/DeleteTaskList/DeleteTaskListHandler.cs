using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.TaskLists.DeleteTaskList;

/// <summary>
/// Deletes one of the current user's lists. Its tasks are deleted by the database cascade (<c>Tasks.ListId</c>,
/// SPEC 10.4) in the same statement. The Inbox can't be deleted.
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

        db.TaskLists.Remove(list);
        await db.SaveChangesAsync(ct);
    }
}
