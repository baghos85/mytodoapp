using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CompleteTask;
using MyTodoApp.Application.Tasks.GetCompletedTasks;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetTodayTasks;
using MyTodoApp.Application.Tasks.GetUpcomingTasks;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The assistant's tools (SPEC 11.6): thin methods over the existing handlers, for the signed-in user.</summary>
public sealed class TaskTools(ToolRunner runner, AssistantTurnContext turn)
{
    public const int MaxTasks = 50;

    [Description("Gets the user's lists.")]
    public Task<object> GetListsAsync(CancellationToken ct) => runner.RunAsync("get_lists", async services =>
    {
        var handler = services.GetRequiredService<IQueryHandler<GetTaskListsQuery, TaskListCollectionDto>>();
        var lists = await handler.HandleAsync(new GetTaskListsQuery(), ct);
        return new ListsResult(
            [.. lists.Items.Select(l => new ListItem(l.Id, l.Name, l.IsDefault, l.OpenTaskCount))]);
    });


    [Description("Gets the user's open tasks, or the completed ones for the view 'completed'.")]
    public Task<object> GetTasksAsync(
        [Description("Required: today, upcoming, completed or list.")] string? view = null,
        [Description("The id of the list. Required for the view 'list'.")] string? listId = null,
        CancellationToken ct = default) => runner.RunAsync("get_tasks", async services =>
        {
            TaskCollectionDto tasks;
            switch (view)
            {
                case "today":
                    tasks = await QueryAsync<GetTodayTasksQuery, TaskCollectionDto>(
                        services, new GetTodayTasksQuery(turn.TimeZone), ct);
                    break;
                case "upcoming":
                    tasks = await QueryAsync<GetUpcomingTasksQuery, TaskCollectionDto>(
                        services, new GetUpcomingTasksQuery(turn.TimeZone), ct);
                    break;
                case "completed":
                    tasks = await QueryAsync<GetCompletedTasksQuery, TaskCollectionDto>(
                        services, new GetCompletedTasksQuery(), ct);
                    break;
                case "list":
                    if (!Guid.TryParse(listId, out var id))
                    {
                        return new ToolError("listId is missing or not an id.");
                    }

                    tasks = await QueryAsync<GetListTasksQuery, TaskCollectionDto>(
                        services, new GetListTasksQuery(id, GetListTasksHandler.OpenStatus), ct);
                    break;
                default:
                    return new ToolError("view must be today, upcoming, completed or list.");
            }

            return new TasksResult(
                [.. tasks.Items.Take(MaxTasks).Select(ToItem)],
                More: tasks.Truncated || tasks.Items.Count > MaxTasks);
        });

    [Description("Marks one of the user's tasks as done.")]
    public Task<object> CompleteTaskAsync(
        [Description("Required: the id of the task.")] string? taskId = null) => runner.RunAsync("complete_task", async services =>
        {
            if (!Guid.TryParse(taskId, out var id))
            {
                return new ToolError("taskId is missing or not an id.");
            }

            // A write that has started is finished, even if the user leaves (SPEC 11.6).
            var handler = services.GetRequiredService<ICommandHandler<CompleteTaskCommand>>();
            await handler.HandleAsync(new CompleteTaskCommand(id), CancellationToken.None);
            return new OkResult(true);
        }, changesData: true);


    private static TaskItem ToItem(TaskDto task) =>
        new(task.Id, task.Title, task.DueDate, task.Priority.ToString().ToLowerInvariant(), task.ListName);

    private static Task<TResult> QueryAsync<TQuery, TResult>(
        IServiceProvider services, TQuery query, CancellationToken ct) =>
        services.GetRequiredService<IQueryHandler<TQuery, TResult>>().HandleAsync(query, ct);
}

/// <summary>Result of <c>get_lists</c>.</summary>
public sealed record ListsResult(IReadOnlyList<ListItem> Lists);

/// <summary>One list, with only what the model needs.</summary>
public sealed record ListItem(Guid Id, string Name, bool IsInbox, int OpenTaskCount);


/// <summary>Result of <c>get_tasks</c>: at most 50 tasks; <c>More</c> says that there are others.</summary>
public sealed record TasksResult(IReadOnlyList<TaskItem> Tasks, bool More);

/// <summary>One task, with only what the model needs. Never the notes (SPEC 11.6).</summary>
public sealed record TaskItem(Guid Id, string Title, DateOnly? DueDate, string Priority, string List);
public sealed record OkResult(bool Ok);
