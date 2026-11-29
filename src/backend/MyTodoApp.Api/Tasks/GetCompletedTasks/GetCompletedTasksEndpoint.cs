using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.GetCompletedTasks;
using MyTodoApp.Application.Tasks.GetListTasks;

namespace MyTodoApp.Api.Tasks.GetCompletedTasks;

/// <summary>
/// Endpoint 19, <c>GET /api/v1/tasks/completed</c>: <c>200 { items, truncated }</c> with the completed tasks from all
/// lists, most recently completed first (SPEC 5.4).
/// </summary>
public static class GetCompletedTasksEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/completed", HandleAsync)
            .WithName("GetCompletedTasks");

    internal static async Task<Ok<TaskCollectionDto>> HandleAsync(
        IQueryHandler<GetCompletedTasksQuery, TaskCollectionDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetCompletedTasksQuery(), ct));
}
