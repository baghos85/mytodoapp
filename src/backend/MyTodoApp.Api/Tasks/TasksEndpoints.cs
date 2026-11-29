using MyTodoApp.Api.TaskLists;
using MyTodoApp.Api.Tasks.CompleteTask;
using MyTodoApp.Api.Tasks.CreateTask;
using MyTodoApp.Api.Tasks.DeleteTask;
using MyTodoApp.Api.Tasks.GetCompletedTasks;
using MyTodoApp.Api.Tasks.GetListTasks;
using MyTodoApp.Api.Tasks.GetTask;
using MyTodoApp.Api.Tasks.GetTodayTasks;
using MyTodoApp.Api.Tasks.GetUpcomingTasks;
using MyTodoApp.Api.Tasks.UncompleteTask;
using MyTodoApp.Api.Tasks.UpdateTask;

namespace MyTodoApp.Api.Tasks;

public static class TasksEndpoints
{
    public const string Prefix = "/api/v1/tasks";
    public const string ListTasksPrefix = TaskListsEndpoints.Prefix + "/{listId:guid}/tasks";

    /// <summary>
    /// The two task groups (SPEC 4.6, 10.3): <c>/api/v1/task-lists/{listId:guid}/tasks</c> (endpoints 10, 11) and
    /// <c>/api/v1/tasks</c> (endpoints 12 to 16, <c>{taskId:guid}</c> routes, so a non-GUID id is a <c>404</c>; and the
    /// smart views 17 to 19, <c>today</c>, <c>upcoming</c> and <c>completed</c>, which the GUID constraint never matches).
    /// Every endpoint requires a signed-in user and only sees that user's tasks and lists.
    /// </summary>
    public static IEndpointRouteBuilder MapTasksEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var listTasks = endpoints.MapGroup(ListTasksPrefix)
            .WithTags("Tasks")
            .RequireAuthorization();

        GetListTasksEndpoint.Map(listTasks);
        CreateTaskEndpoint.Map(listTasks);

        var tasks = endpoints.MapGroup(Prefix)
            .WithTags("Tasks")
            .RequireAuthorization();

        GetTaskEndpoint.Map(tasks);
        UpdateTaskEndpoint.Map(tasks);
        DeleteTaskEndpoint.Map(tasks);
        CompleteTaskEndpoint.Map(tasks);
        UncompleteTaskEndpoint.Map(tasks);
        GetTodayTasksEndpoint.Map(tasks);
        GetUpcomingTasksEndpoint.Map(tasks);
        GetCompletedTasksEndpoint.Map(tasks);

        return endpoints;
    }

    /// <summary>Relative URL of one task, used for the <c>Location</c> header.</summary>
    public static string TaskUrl(Guid taskId) => $"{Prefix}/{taskId}";
}
