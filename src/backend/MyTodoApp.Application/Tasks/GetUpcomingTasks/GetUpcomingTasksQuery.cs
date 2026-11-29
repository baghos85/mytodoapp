namespace MyTodoApp.Application.Tasks.GetUpcomingTasks;

/// <summary>
/// Endpoint 18, <c>GET /api/v1/tasks/upcoming?timeZone={iana}</c>: the signed-in user's open tasks due after today
/// (no horizon). <see cref="TimeZone"/> is the raw query value.
/// </summary>
public sealed record GetUpcomingTasksQuery(string? TimeZone);
