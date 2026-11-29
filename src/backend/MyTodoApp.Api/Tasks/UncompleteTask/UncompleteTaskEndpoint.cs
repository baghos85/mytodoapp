using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.UncompleteTask;

namespace MyTodoApp.Api.Tasks.UncompleteTask;

/// <summary>
/// Endpoint 16, <c>POST /api/v1/tasks/{taskId}/uncomplete</c> (no body): <c>204</c>, idempotent; <c>404</c> if the
/// task doesn't exist or belongs to another user.
/// </summary>
public static class UncompleteTaskEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{taskId:guid}/uncomplete", HandleAsync)
            .WithName("UncompleteTask")
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<NoContent> HandleAsync(
        Guid taskId,
        ICommandHandler<UncompleteTaskCommand> handler,
        CancellationToken ct)
    {
        await handler.HandleAsync(new UncompleteTaskCommand(taskId), ct);
        return TypedResults.NoContent();
    }
}
