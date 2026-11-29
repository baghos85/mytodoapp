using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.UncompleteTask;

/// <summary>Marks one of the current user's tasks open again and clears <c>completedAt</c>. Idempotent.</summary>
public sealed class UncompleteTaskHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UncompleteTaskCommand>
{
    /// <exception cref="TaskNotFoundException">No such task, or it belongs to another user.</exception>
    public async Task HandleAsync(UncompleteTaskCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == command.TaskId && t.UserId == userId, ct)
            ?? throw new TaskNotFoundException();

        task.Uncomplete(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }
}
