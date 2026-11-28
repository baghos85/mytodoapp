using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.RenameTaskList;

namespace MyTodoApp.Api.TaskLists.RenameTaskList;

/// <summary>
/// Endpoint 8, <c>PUT /api/v1/task-lists/{listId}</c>: <c>204</c>; <c>400 errors.name</c>; <c>404</c>;
/// <c>409</c> duplicate name or the list is the Inbox.
/// </summary>
public static class RenameTaskListEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPut("/{listId:guid}", HandleAsync)
            .WithName("RenameTaskList")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    internal static async Task<NoContent> HandleAsync(
        Guid listId,
        RenameTaskListRequest request,
        ICommandHandler<RenameTaskListCommand> handler,
        CancellationToken ct)
    {
        await handler.HandleAsync(new RenameTaskListCommand(listId, request.Name!), ct);
        return TypedResults.NoContent();
    }
}
