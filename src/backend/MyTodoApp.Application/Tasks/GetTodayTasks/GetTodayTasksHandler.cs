using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Common.Time;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetTask;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Tasks.GetTodayTasks;

/// <summary>
/// The Today view (SPEC 5.2): the current user's open tasks from all lists with <c>dueDate &lt;= today</c> in the
/// user's time zone (overdue included; tasks without a due date excluded), sorted per SPEC 5.4. At most 500 items;
/// <c>truncated</c> means more exist.
/// </summary>
public sealed class GetTodayTasksHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetTodayTasksQuery, TaskCollectionDto>
{
    /// <exception cref="DomainValidationException">The time zone is missing or unknown (<c>errors.timeZone</c>).</exception>
    public async Task<TaskCollectionDto> HandleAsync(GetTodayTasksQuery query, CancellationToken ct)
    {
        var today = timeProvider.GetToday(UserTimeZone.Resolve(query.TimeZone));
        var userId = currentUser.UserId;

        var fetched = await db.Tasks
            .AsNoTracking()
            .Where(task => task.UserId == userId && !task.IsCompleted && task.DueDate != null && task.DueDate <= today)
            .OrderOpen()
            .Take(TaskCollectionDto.FetchCount)
            .SelectDto(db.TaskLists.AsNoTracking())
            .ToListAsync(ct);

        return TaskCollectionDto.FromFetched(fetched);
    }
}
