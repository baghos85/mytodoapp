using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetListTasks;

namespace MyTodoApp.Api.Tasks.GetListTasks;

/// <summary>
/// Endpoint 10, <c>GET /api/v1/task-lists/{listId}/tasks?status=open|completed|all</c>: <c>200 { items, truncated }</c>
/// sorted per SPEC 5.4; <c>400 errors.status</c> for an unknown status; <c>404</c> if the list doesn't exist or
/// belongs to another user.
/// </summary>
public static class GetListTasksEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", HandleAsync)
            .WithName("GetListTasks")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<Ok<TaskCollectionDto>> HandleAsync(
        Guid listId,
        string? status,
        IQueryHandler<GetListTasksQuery, TaskCollectionDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetListTasksQuery(listId, status), ct));
}
