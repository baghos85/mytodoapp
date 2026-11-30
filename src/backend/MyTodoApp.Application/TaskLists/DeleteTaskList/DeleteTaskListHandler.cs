using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.TaskLists.DeleteTaskList;

/// <summary>
/// Deletes one of the current user's lists and its tasks in one transaction. There is no database cascade: the tasks
/// are deleted explicitly, by primary key, before the list, so only these rows are locked (SPEC 10.4, ADR-029).
/// The Inbox can't be deleted.
/// A concurrent change by the same user (e.g. the list deleted on another device meanwhile) retries once with a fresh
/// load (then <c>404</c> if the list is gone), else <c>409</c> (<see cref="IAppDbContext.ExecuteInTransactionAsync"/>).
/// </summary>
public sealed class DeleteTaskListHandler(IAppDbContext db, ICurrentUser currentUser)
    : ICommandHandler<DeleteTaskListCommand>
{
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    /// <exception cref="ConflictException">The list is the Inbox, or it kept changing while being deleted.</exception>
    public async Task HandleAsync(DeleteTaskListCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var list = await db.TaskLists.SingleOrDefaultAsync(
                        l => l.Id == command.ListId && l.UserId == userId,
                        token)
                    ?? throw new TaskListNotFoundException();

                list.EnsureCanBeDeleted();

                var taskIds = await db.Tasks
                    .Where(t => t.ListId == list.Id && t.UserId == userId)
                    .Select(t => t.Id)
                    .ToListAsync(token);
                await db.DeleteTasksByIdAsync(taskIds, token);

                // By key; 0 rows (deleted meanwhile) is a lost race and retries.
                db.TaskLists.Remove(list);
                await db.SaveChangesAsync(token);
            },
            ct);
    }
}
