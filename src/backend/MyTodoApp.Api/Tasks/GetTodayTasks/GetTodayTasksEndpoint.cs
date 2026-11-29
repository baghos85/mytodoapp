using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetTodayTasks;

namespace MyTodoApp.Api.Tasks.GetTodayTasks;

/// <summary>
/// Endpoint 17, <c>GET /api/v1/tasks/today?timeZone={iana}</c>: <c>200 { items, truncated }</c> with the open tasks
/// due today or earlier, sorted per SPEC 5.4; <c>400 errors.timeZone</c> if the time zone is missing or unknown.
/// </summary>
public static class GetTodayTasksEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/today", HandleAsync)
            .WithName("GetTodayTasks")
            .ProducesValidationProblem();

    internal static async Task<Ok<TaskCollectionDto>> HandleAsync(
        string? timeZone,
        IQueryHandler<GetTodayTasksQuery, TaskCollectionDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetTodayTasksQuery(timeZone), ct));
}
