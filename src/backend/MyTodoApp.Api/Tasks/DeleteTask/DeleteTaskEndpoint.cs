using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.DeleteTask;

namespace MyTodoApp.Api.Tasks.DeleteTask;

/// <summary>
/// Endpoint 14, <c>DELETE /api/v1/tasks/{taskId}</c>: <c>204</c>, the task is gone; <c>404</c> if it doesn't exist or
/// belongs to another user.
/// </summary>
public static class DeleteTaskEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapDelete("/{taskId:guid}", HandleAsync)
            .WithName("DeleteTask")
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<NoContent> HandleAsync(
        Guid taskId,
        ICommandHandler<DeleteTaskCommand> handler,
        CancellationToken ct)
    {
        await handler.HandleAsync(new DeleteTaskCommand(taskId), ct);
        return TypedResults.NoContent();
    }
}
