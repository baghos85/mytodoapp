using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Api.Tasks.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CreateTask;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Api.Tasks.CreateTask;

/// <summary>
/// Endpoint 11, <c>POST /api/v1/task-lists/{listId}/tasks</c>: <c>201</c> with <c>Location: /api/v1/tasks/{id}</c>
/// and the new task; <c>400</c> validation; <c>404</c> if the list doesn't exist or belongs to another user.
/// </summary>
public static class CreateTaskEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", HandleAsync)
            .WithName("CreateTask")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

    internal static async Task<Created<TaskDto>> HandleAsync(
        Guid listId,
        CreateTaskRequest request,
        ICommandHandler<CreateTaskCommand, TaskDto> handler,
        CancellationToken ct)
    {
        var command = new CreateTaskCommand(
            listId,
            request.Title!,
            request.Notes,
            TaskFieldValidation.ParseDueDate(request.DueDate),
            TaskFieldValidation.ParsePriority(request.Priority, TaskPriority.Medium),
            TaskFieldValidation.ParseDueTime(request.DueTime),
            request.DurationMinutes);

        var task = await handler.HandleAsync(command, ct);
        return TypedResults.Created(TasksEndpoints.TaskUrl(task.Id), task);
    }
}
