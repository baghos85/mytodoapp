using MyTodoApp.Api.TaskLists.CreateTaskList;
using MyTodoApp.Api.TaskLists.DeleteTaskList;
using MyTodoApp.Api.TaskLists.GetTaskList;
using MyTodoApp.Api.TaskLists.GetTaskLists;
using MyTodoApp.Api.TaskLists.RenameTaskList;

namespace MyTodoApp.Api.TaskLists;

public static class TaskListsEndpoints
{
    public const string Prefix = "/api/v1/task-lists";

    /// <summary>
    /// The <c>/api/v1/task-lists</c> group (SPEC 4.5, endpoints 5 to 9). Every endpoint requires a signed-in user and
    /// only sees that user's lists; list ids use the <c>{listId:guid}</c> constraint, so a non-GUID id is a <c>404</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapTaskListsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix)
            .WithTags("TaskLists")
            .RequireAuthorization();

        GetTaskListsEndpoint.Map(group);
        GetTaskListEndpoint.Map(group);
        CreateTaskListEndpoint.Map(group);
        RenameTaskListEndpoint.Map(group);
        DeleteTaskListEndpoint.Map(group);

        return endpoints;
    }

    /// <summary>Relative URL of one list, used for the <c>Location</c> header.</summary>
    public static string ListUrl(Guid listId) => $"{Prefix}/{listId}";
}
