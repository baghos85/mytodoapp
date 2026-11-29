using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.CompleteTask;

namespace MyTodoApp.Api.Tasks.CompleteTask;

/// <summary>
/// Endpoint 15, <c>POST /api/v1/tasks/{taskId}/complete</c> (no body): <c>204</c>, idempotent; <c>404</c> if the task
/// doesn't exist or belongs to another user.
/// </summary>
public static class CompleteTaskEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{taskId:guid}/complete", HandleAsync)
            .WithName("CompleteTask")
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<NoContent> HandleAsync(
        Guid taskId,
        ICommandHandler<CompleteTaskCommand> handler,
        CancellationToken ct)
    {
        await handler.HandleAsync(new CompleteTaskCommand(taskId), ct);
        return TypedResults.NoContent();
    }
}
