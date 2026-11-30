using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.CreateTaskList;

namespace MyTodoApp.Api.TaskLists.CreateTaskList;

/// <summary>
/// Endpoint 7, <c>POST /api/v1/task-lists</c>: <c>201</c> with <c>Location</c> and the new list;
/// <c>400 errors.name</c>; <c>401</c> if not signed in or if the account no longer exists (like <c>GET /auth/me</c>);
/// <c>409</c> duplicate name or 100-list limit reached.
/// </summary>
public static class CreateTaskListEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", HandleAsync)
            .WithName("CreateTaskList")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

    internal static async Task<Created<TaskListDto>> HandleAsync(
        CreateTaskListRequest request,
        ICommandHandler<CreateTaskListCommand, TaskListDto> handler,
        CancellationToken ct)
    {
        var list = await handler.HandleAsync(new CreateTaskListCommand(request.Name!), ct);
        return TypedResults.Created(TaskListsEndpoints.ListUrl(list.Id), list);
    }
}
