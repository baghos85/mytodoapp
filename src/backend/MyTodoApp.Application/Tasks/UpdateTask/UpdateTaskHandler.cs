using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.UpdateTask;

/// <summary>
/// Updates one of the current user's tasks (full replacement of title, notes, due date and priority; due time and
/// duration as described on <see cref="UpdateTaskCommand"/>) and moves it if
/// the list differs. The target list must belong to the same user, so <c>TodoTask.UserId</c> stays equal to the
/// list's <c>UserId</c> (ADR-015). Completion state and <c>completedAt</c> are kept (SPEC 5.5).
/// </summary>
public sealed class UpdateTaskHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateTaskCommand>
{
    /// <exception cref="TaskNotFoundException">No such task, or it belongs to another user.</exception>
    /// <exception cref="TaskListNotFoundException">The target list doesn't exist or belongs to another user.</exception>
    /// <exception cref="DomainValidationException">Invalid title, notes, due date, due time, duration or priority.</exception>
    public async Task HandleAsync(UpdateTaskCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == command.TaskId && t.UserId == userId, ct)
            ?? throw new TaskNotFoundException();

        if (command.ListId != task.ListId
            && !await db.TaskLists.AnyAsync(l => l.Id == command.ListId && l.UserId == userId, ct))
        {
            throw new TaskListNotFoundException();
        }

        var now = timeProvider.GetUtcNow();
        task.Update(
            command.Title, command.Notes, command.DueDate, command.Priority, now, command.DueTime, command.DurationMinutes);
        task.MoveTo(command.ListId, now);

        await db.SaveChangesAsync(ct);
    }
}
