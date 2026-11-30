using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.TaskLists.GetTaskList;

/// <summary>One of the current user's lists with its open and completed task counts.</summary>
public sealed class GetTaskListHandler(IAppDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetTaskListQuery, TaskListDto>
{
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    public async Task<TaskListDto> HandleAsync(GetTaskListQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        return await db.TaskLists
            .AsNoTracking()
            .Where(list => list.Id == query.ListId && list.UserId == userId)
            .SelectDto(db.Tasks.AsNoTracking())
            .SingleOrDefaultAsync(ct)
            ?? throw new TaskListNotFoundException();
    }
}
