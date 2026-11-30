using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;

namespace MyTodoApp.Api.TaskLists.GetTaskLists;

/// <summary>Endpoint 5, <c>GET /api/v1/task-lists</c>: <c>200 { items }</c>, Inbox first, then by name.</summary>
public static class GetTaskListsEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", HandleAsync)
            .WithName("GetTaskLists");

    internal static async Task<Ok<TaskListCollectionDto>> HandleAsync(
        IQueryHandler<GetTaskListsQuery, TaskListCollectionDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetTaskListsQuery(), ct));
}
