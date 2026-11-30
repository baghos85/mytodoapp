using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;

namespace MyTodoApp.Application.TaskLists.GetTaskLists;

/// <summary>
/// The current user's lists (at most 100, so no pagination), sorted Inbox first, then by name, then by id
/// (SPEC 5.4). The name order is case-insensitive through the database's default collation (SPEC 10.4).
/// </summary>
public sealed class GetTaskListsHandler(IAppDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetTaskListsQuery, TaskListCollectionDto>
{
    public async Task<TaskListCollectionDto> HandleAsync(GetTaskListsQuery query, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var items = await db.TaskLists
            .AsNoTracking()
            .Where(list => list.UserId == userId)
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => list.Name)
            .ThenBy(list => list.Id)
            .SelectDto(db.Tasks.AsNoTracking())
            .ToListAsync(ct);

        return new TaskListCollectionDto(items);
    }
}
