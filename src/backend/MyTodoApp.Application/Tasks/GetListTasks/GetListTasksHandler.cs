using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.GetTask;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Tasks.GetListTasks;

/// <summary>
/// The tasks of one of the current user's lists, filtered by status and sorted per SPEC 5.4 (list view):
/// <c>open</c> (default) and <c>completed</c> in their own order; <c>all</c> = open tasks first, then completed tasks.
/// At most 500 items; <c>truncated</c> means more exist.
/// </summary>
public sealed class GetListTasksHandler(IAppDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetListTasksQuery, TaskCollectionDto>
{
    public const string OpenStatus = "open";
    public const string CompletedStatus = "completed";
    public const string AllStatus = "all";
    public const string InvalidStatusMessage = "The status must be open, completed or all.";

    /// <exception cref="DomainValidationException">The status is not <c>open</c>, <c>completed</c> or <c>all</c>.</exception>
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    public async Task<TaskCollectionDto> HandleAsync(GetListTasksQuery query, CancellationToken ct)
    {
        var status = query.Status ?? OpenStatus;
        if (status is not (OpenStatus or CompletedStatus or AllStatus))
        {
            throw new DomainValidationException("status", InvalidStatusMessage);
        }

        var userId = currentUser.UserId;
        if (!await db.TaskLists.AnyAsync(list => list.Id == query.ListId && list.UserId == userId, ct))
        {
            throw new TaskListNotFoundException();
        }

        var tasks = db.Tasks
            .AsNoTracking()
            .Where(task => task.ListId == query.ListId && task.UserId == userId);

        var fetched = new List<TaskDto>();
        if (status is OpenStatus or AllStatus)
        {
            var open = tasks.Where(task => !task.IsCompleted).OrderOpen();
            fetched.AddRange(await FetchAsync(open, TaskCollectionDto.FetchCount, ct));
        }

        // "all": completed tasks follow the open ones, so they are only needed while the cap isn't reached yet.
        var remaining = TaskCollectionDto.FetchCount - fetched.Count;
        if (status is (CompletedStatus or AllStatus) && remaining > 0)
        {
            fetched.AddRange(await FetchAsync(tasks.Where(task => task.IsCompleted).OrderCompleted(), remaining, ct));
        }

        return TaskCollectionDto.FromFetched(fetched);
    }

    private Task<List<TaskDto>> FetchAsync(IOrderedQueryable<TodoTask> ordered, int count, CancellationToken ct) =>
        ordered.Take(count).SelectDto(db.TaskLists.AsNoTracking()).ToListAsync(ct);
}
