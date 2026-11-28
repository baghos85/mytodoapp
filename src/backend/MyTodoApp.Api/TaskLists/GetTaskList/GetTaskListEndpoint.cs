using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.GetTaskList;
using MyTodoApp.Application.TaskLists.GetTaskLists;

namespace MyTodoApp.Api.TaskLists.GetTaskList;

/// <summary>
/// Endpoint 6, <c>GET /api/v1/task-lists/{listId}</c>: <c>200 TaskListDto</c>; <c>404</c> if the list doesn't exist
/// or belongs to another user.
/// </summary>
public static class GetTaskListEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{listId:guid}", HandleAsync)
            .WithName("GetTaskList")
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<Ok<TaskListDto>> HandleAsync(
        Guid listId,
        IQueryHandler<GetTaskListQuery, TaskListDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetTaskListQuery(listId), ct));
}
