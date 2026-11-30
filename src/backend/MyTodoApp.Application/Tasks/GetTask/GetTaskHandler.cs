using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.GetTask;

/// <summary>One of the current user's tasks, with its list's name.</summary>
public sealed class GetTaskHandler(IAppDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetTaskQuery, TaskDto>
{
    /// <exception cref="TaskNotFoundException">No such task, or it belongs to another user.</exception>
    public async Task<TaskDto> HandleAsync(GetTaskQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        return await db.Tasks
            .AsNoTracking()
            .Where(task => task.Id == query.TaskId && task.UserId == userId)
            .SelectDto(db.TaskLists.AsNoTracking())
            .SingleOrDefaultAsync(ct)
            ?? throw new TaskNotFoundException();
    }
}
