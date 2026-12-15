using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.CreateTask;

/// <summary>
/// Creates an open task in one of the current user's lists. The task's owner is the list's owner, so
/// <c>TodoTask.UserId</c> always equals the list's <c>UserId</c> (ADR-015).
/// </summary>
public sealed class CreateTaskHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateTaskCommand, TaskDto>
{
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    /// <exception cref="DomainValidationException">Invalid title, notes, due date or priority.</exception>
    public async Task<TaskDto> HandleAsync(CreateTaskCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var list = await db.TaskLists
            .AsNoTracking()
            .Where(l => l.Id == command.ListId && l.UserId == userId)
            .Select(l => new { l.Id, l.UserId, l.Name })
            .SingleOrDefaultAsync(ct)
            ?? throw new TaskListNotFoundException();

        var task = TodoTask.Create(
            list.UserId,
            list.Id,
            command.Title,
            command.Notes,
            command.DueDate,
            command.Priority,
            timeProvider.GetUtcNow(),
            command.DueTime,
            command.DurationMinutes);

        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);
        return task.ToDto(list.Name);
    }
}
