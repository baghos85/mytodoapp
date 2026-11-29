using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetTask;

namespace MyTodoApp.Application.Tasks.GetCompletedTasks;

/// <summary>
/// The Completed view (SPEC 5.2): the current user's completed tasks from all lists, any due date (or none), most
/// recently completed first (SPEC 5.4). At most 500 items; <c>truncated</c> means more exist.
/// </summary>
public sealed class GetCompletedTasksHandler(IAppDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetCompletedTasksQuery, TaskCollectionDto>
{
    public async Task<TaskCollectionDto> HandleAsync(GetCompletedTasksQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;

        var fetched = await db.Tasks
            .AsNoTracking()
            .Where(task => task.UserId == userId && task.IsCompleted)
            .OrderCompleted()
            .Take(TaskCollectionDto.FetchCount)
            .SelectDto(db.TaskLists.AsNoTracking())
            .ToListAsync(ct);

        return TaskCollectionDto.FromFetched(fetched);
    }
}
