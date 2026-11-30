using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.TaskLists.CreateTaskList;

/// <summary>
/// Creates a regular list (<c>isDefault: false</c>, no tasks yet). Checks the 100-list cap (Inbox included), then
/// name uniqueness among the user's lists (after trimming; case-insensitive through the database collation,
/// SPEC 10.4). A concurrent duplicate is still caught by the unique index (<c>SaveChangesAsync</c> throws
/// <see cref="ConflictException"/>).
/// </summary>
public sealed class CreateTaskListHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateTaskListCommand, TaskListDto>
{
    /// <exception cref="DomainValidationException">The name is blank or too long after trimming.</exception>
    /// <exception cref="ConflictException">The user already has 100 lists, or a list with this name.</exception>
    /// <exception cref="AccountNotFoundException">The account was deleted on another device; nothing is saved.</exception>
    public async Task<TaskListDto> HandleAsync(CreateTaskListCommand command, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var list = TaskList.Create(userId, command.Name, timeProvider.GetUtcNow());

        var listCount = await db.TaskLists.CountAsync(l => l.UserId == userId, ct);
        if (listCount >= TaskList.MaxListsPerUser)
        {
            throw new ConflictException(TaskList.LimitReachedMessage);
        }

        if (await db.TaskLists.AnyAsync(l => l.UserId == userId && l.Name == list.Name, ct))
        {
            throw new ConflictException(TaskList.DuplicateNameMessage);
        }

        db.TaskLists.Add(list);
        await db.SaveChangesAsync(ct);
        return list.ToDto(openTaskCount: 0, completedTaskCount: 0);
    }
}
