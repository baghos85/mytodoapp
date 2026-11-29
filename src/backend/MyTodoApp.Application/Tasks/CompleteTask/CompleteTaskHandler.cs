using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.CompleteTask;

/// <summary>
/// Marks one of the current user's tasks completed, with <c>completedAt</c> = now (UTC). Idempotent: an already
/// completed task keeps its original <c>completedAt</c>.
/// </summary>
public sealed class CompleteTaskHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CompleteTaskCommand>
{
    /// <exception cref="TaskNotFoundException">No such task, or it belongs to another user.</exception>
    public async Task HandleAsync(CompleteTaskCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == command.TaskId && t.UserId == userId, ct)
            ?? throw new TaskNotFoundException();

        task.Complete(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }
}
