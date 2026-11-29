namespace MyTodoApp.Application.Tasks.GetTodayTasks;

/// <summary>
/// Endpoint 17, <c>GET /api/v1/tasks/today?timeZone={iana}</c>: the signed-in user's open tasks due today or earlier
/// (overdue included). <see cref="TimeZone"/> is the raw query value.
/// </summary>
public sealed record GetTodayTasksQuery(string? TimeZone);
