using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.GetTask;

namespace MyTodoApp.Api.Tasks.GetTask;

/// <summary>
/// Endpoint 12, <c>GET /api/v1/tasks/{taskId}</c>: <c>200 TaskDto</c>; <c>404</c> if the task doesn't exist or
/// belongs to another user.
/// </summary>
public static class GetTaskEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{taskId:guid}", HandleAsync)
            .WithName("GetTask")
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<Ok<TaskDto>> HandleAsync(
        Guid taskId,
        IQueryHandler<GetTaskQuery, TaskDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetTaskQuery(taskId), ct));
}
