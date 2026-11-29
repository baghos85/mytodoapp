using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Common.Time;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetTask;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Tasks.GetUpcomingTasks;

/// <summary>
/// The Upcoming view (SPEC 5.2): the current user's open tasks from all lists with <c>dueDate &gt; today</c> in the
/// user's time zone, with no horizon, sorted per SPEC 5.4. At most 500 items; <c>truncated</c> means more exist.
/// </summary>
public sealed class GetUpcomingTasksHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetUpcomingTasksQuery, TaskCollectionDto>
{
    /// <exception cref="DomainValidationException">The time zone is missing or unknown (<c>errors.timeZone</c>).</exception>
    public async Task<TaskCollectionDto> HandleAsync(GetUpcomingTasksQuery query, CancellationToken ct)
    {
        var today = timeProvider.GetToday(UserTimeZone.Resolve(query.TimeZone));
        var userId = currentUser.UserId;

        var fetched = await db.Tasks
            .AsNoTracking()
            .Where(task => task.UserId == userId && !task.IsCompleted && task.DueDate > today)
            .OrderOpen()
            .Take(TaskCollectionDto.FetchCount)
            .SelectDto(db.TaskLists.AsNoTracking())
            .ToListAsync(ct);

        return TaskCollectionDto.FromFetched(fetched);
    }
}
