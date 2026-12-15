using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Api.Tasks.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.UpdateTask;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Api.Tasks.UpdateTask;

/// <summary>
/// Endpoint 13, <c>PUT /api/v1/tasks/{taskId}</c>: <c>204</c>, the task is updated (and moved if <c>listId</c>
/// differs); <c>400</c> validation; <c>404</c> if the task or the target list doesn't exist or belongs to another user.
/// </summary>
public static class UpdateTaskEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPut("/{taskId:guid}", HandleAsync)
            .WithName("UpdateTask")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<NoContent> HandleAsync(
        Guid taskId,
        UpdateTaskRequest request,
        ICommandHandler<UpdateTaskCommand> handler,
        CancellationToken ct)
    {
        // [Required] guarantees Priority has a value; the Medium default is never used.
        var command = new UpdateTaskCommand(
            taskId,
            request.Title!,
            request.Notes,
            TaskFieldValidation.ParseDueDate(request.DueDate),
            TaskFieldValidation.ParsePriority(request.Priority, TaskPriority.Medium),
            request.ListId!.Value,
            request.HasDueTime ? Optional<TimeOnly?>.Of(TaskFieldValidation.ParseDueTime(request.DueTime)) : default,
            request.HasDurationMinutes ? Optional<int?>.Of(request.DurationMinutes) : default);

        await handler.HandleAsync(command, ct);
        return TypedResults.NoContent();
    }
}
