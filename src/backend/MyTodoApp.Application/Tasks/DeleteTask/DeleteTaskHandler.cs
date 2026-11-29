using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.DeleteTask;

/// <summary>Deletes one of the current user's tasks (hard delete, no undo; SPEC 3.4).</summary>
public sealed class DeleteTaskHandler(IAppDbContext db, ICurrentUser currentUser)
    : ICommandHandler<DeleteTaskCommand>
{
    /// <exception cref="TaskNotFoundException">No such task, or it belongs to another user.</exception>
    public async Task HandleAsync(DeleteTaskCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == command.TaskId && t.UserId == userId, ct)
            ?? throw new TaskNotFoundException();

        db.Tasks.Remove(task);
        await db.SaveChangesAsync(ct);
    }
}
