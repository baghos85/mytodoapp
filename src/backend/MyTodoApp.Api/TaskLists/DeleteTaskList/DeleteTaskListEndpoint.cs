using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.DeleteTaskList;

namespace MyTodoApp.Api.TaskLists.DeleteTaskList;

/// <summary>
/// Endpoint 9, <c>DELETE /api/v1/task-lists/{listId}</c>: <c>204</c>, the list and its tasks are gone; <c>404</c>;
/// <c>409</c> if the list is the Inbox.
/// </summary>
public static class DeleteTaskListEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapDelete("/{listId:guid}", HandleAsync)
            .WithName("DeleteTaskList")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    internal static async Task<NoContent> HandleAsync(
        Guid listId,
        ICommandHandler<DeleteTaskListCommand> handler,
        CancellationToken ct)
    {
        await handler.HandleAsync(new DeleteTaskListCommand(listId), ct);
        return TypedResults.NoContent();
    }
}
