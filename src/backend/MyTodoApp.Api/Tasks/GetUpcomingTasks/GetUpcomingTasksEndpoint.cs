using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetUpcomingTasks;

namespace MyTodoApp.Api.Tasks.GetUpcomingTasks;

/// <summary>
/// Endpoint 18, <c>GET /api/v1/tasks/upcoming?timeZone={iana}</c>: <c>200 { items, truncated }</c> with the open
/// tasks due after today, sorted per SPEC 5.4; <c>400 errors.timeZone</c> if the time zone is missing or unknown.
/// </summary>
public static class GetUpcomingTasksEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/upcoming", HandleAsync)
            .WithName("GetUpcomingTasks")
            .ProducesValidationProblem();

    internal static async Task<Ok<TaskCollectionDto>> HandleAsync(
        string? timeZone,
        IQueryHandler<GetUpcomingTasksQuery, TaskCollectionDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetUpcomingTasksQuery(timeZone), ct));
}
