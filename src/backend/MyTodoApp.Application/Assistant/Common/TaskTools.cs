using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CompleteTask;
using MyTodoApp.Application.Tasks.CreateTask;
using MyTodoApp.Application.Tasks.GetCompletedTasks;
using MyTodoApp.Application.Tasks.GetListTasks;
using MyTodoApp.Application.Tasks.GetTask;
using MyTodoApp.Application.Tasks.GetTodayTasks;
using MyTodoApp.Application.Tasks.GetUpcomingTasks;
using MyTodoApp.Application.Tasks.UpdateTask;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The assistant's tools (SPEC 11.6): thin methods over the existing handlers, for the signed-in user.</summary>
public sealed class TaskTools(ToolRunner runner, AssistantTurnContext turn)
{
    public const int MaxTasks = 50;

    /// <summary>The tools offered to the model, with the names it sees (SPEC 11.6).</summary>
    public IList<AITool> CreateAITools() =>
    [
        AIFunctionFactory.Create(GetListsAsync, "get_lists"),
        AIFunctionFactory.Create(GetTasksAsync, "get_tasks"),
        AIFunctionFactory.Create(CreateTaskAsync, "create_task"),
        AIFunctionFactory.Create(UpdateTaskAsync, "update_task"),
        AIFunctionFactory.Create(CompleteTaskAsync, "complete_task"),
        AIFunctionFactory.Create(DeleteTaskAsync, "delete_task"),
    ];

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


    [Description("Creates a task for the user. Without a list it goes to the Inbox.")]
    public Task<object> CreateTaskAsync(
        [Description("Required: the title.")] string? title = null,
        [Description("The id of a list from get_lists. Leave it out for the Inbox.")] string? listId = null,
        [Description("The due date, YYYY-MM-DD.")] string? dueDate = null,
        [Description("low, medium or high. Default: medium.")] string? priority = null,
        [Description("Notes, only if the user gave some.")] string? notes = null) => runner.RunAsync("create_task", async services =>
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return new ToolError("title is missing.");
            }

            Guid? givenListId = null;
            if (listId is not null)
            {
                if (!Guid.TryParse(listId, out var parsedListId))
                {
                    return new ToolError("listId is not an id.");
                }

                givenListId = parsedListId;
            }

            DateOnly? due = null;
            if (dueDate is not null)
            {
                if (!TryParseDate(dueDate, out var parsedDue))
                {
                    return new ToolError("dueDate must be YYYY-MM-DD.");
                }

                due = parsedDue;
            }

            var taskPriority = TaskPriority.Medium;
            if (priority is not null)
            {
                if (ParsePriority(priority) is not { } parsedPriority)
                {
                    return new ToolError("priority must be low, medium or high.");
                }

                taskPriority = parsedPriority;
            }

            // A write that has started is finished, even if the user leaves (SPEC 11.6).
            var targetListId = givenListId ?? await FindInboxIdAsync(services);
            var handler = services.GetRequiredService<ICommandHandler<CreateTaskCommand, TaskDto>>();
            var task = await handler.HandleAsync(
                new CreateTaskCommand(targetListId, title, notes, due, taskPriority), CancellationToken.None);
            return new CreatedTaskResult(task.Id, task.Title, task.DueDate, task.ListName);
        }, changesData: true);

    [Description("Changes one of the user's tasks. Only the values given change; everything else stays as it is.")]
    public Task<object> UpdateTaskAsync(
        [Description("Required: the id of the task.")] string? taskId = null,
        [Description("A new title.")] string? title = null,
        [Description("A new due date, YYYY-MM-DD.")] string? dueDate = null,
        [Description("true to remove the due date.")] bool? clearDueDate = null,
        [Description("low, medium or high.")] string? priority = null,
        [Description("The id of a list from get_lists, to move the task there.")] string? listId = null) => runner.RunAsync("update_task", async services =>
        {
            if (!Guid.TryParse(taskId, out var id))
            {
                return new ToolError("taskId is missing or not an id.");
            }

            Guid? newListId = null;
            if (listId is not null)
            {
                if (!Guid.TryParse(listId, out var parsedListId))
                {
                    return new ToolError("listId is not an id.");
                }

                newListId = parsedListId;
            }

            DateOnly? newDue = null;
            if (dueDate is not null)
            {
                if (!TryParseDate(dueDate, out var parsedDue))
                {
                    return new ToolError("dueDate must be YYYY-MM-DD.");
                }

                newDue = parsedDue;
            }

            if (newDue is not null && clearDueDate == true)
            {
                return new ToolError("Give dueDate or clearDueDate, not both.");
            }

            TaskPriority? newPriority = null;
            if (priority is not null)
            {
                if (ParsePriority(priority) is not { } parsedPriority)
                {
                    return new ToolError("priority must be low, medium or high.");
                }

                newPriority = parsedPriority;
            }

            // UpdateTask replaces every field: read the task first and keep what was not given, and always the notes.
            var current = await QueryAsync<GetTaskQuery, TaskDto>(services, new GetTaskQuery(id), CancellationToken.None);
            var command = new UpdateTaskCommand(
                id,
                title ?? current.Title,
                current.Notes,
                clearDueDate == true ? null : newDue ?? current.DueDate,
                newPriority ?? current.Priority,
                newListId ?? current.ListId);

            // A write that has started is finished, even if the user leaves (SPEC 11.6).
            var handler = services.GetRequiredService<ICommandHandler<UpdateTaskCommand>>();
            await handler.HandleAsync(command, CancellationToken.None);
            return new OkResult(true);
        }, changesData: true);


    [Description("Asks the user to confirm deleting one of their tasks. It never deletes: the user presses Delete or Cancel.")]
    public Task<object> DeleteTaskAsync(
        [Description("Required: the id of the task.")] string? taskId = null,
        CancellationToken ct = default) => runner.RunAsync("delete_task", async services =>
        {
            if (!Guid.TryParse(taskId, out var id))
            {
                return new ToolError("taskId is missing or not an id.");
            }

            if (turn.ConfirmTaskId is not null)
            {
                return new ToolError("Only one deletion at a time.");
            }

            // Reading the task checks that it is the user's. The card's text comes from it, never from the model.
            var task = await QueryAsync<GetTaskQuery, TaskDto>(services, new GetTaskQuery(id), ct);
            turn.ConfirmTaskId = task.Id;
            turn.Events.Enqueue(new ConfirmationRequiredEvent("deleteTask", task.Id, DeleteSummary.For(task)));
            return new DeleteResult(ConfirmationShown: true, Deleted: false);
        });
    private static async Task<Guid> FindInboxIdAsync(IServiceProvider services)
    {
        var lists = await QueryAsync<GetTaskListsQuery, TaskListCollectionDto>(
            services, new GetTaskListsQuery(), CancellationToken.None);
        return lists.Items.Single(l => l.IsDefault).Id;
    }

    private static bool TryParseDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static TaskPriority? ParsePriority(string value) => value.ToLowerInvariant() switch
    {
        "low" => TaskPriority.Low,
        "medium" => TaskPriority.Medium,
        "high" => TaskPriority.High,
        _ => null,
    };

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

/// <summary>Result of <c>create_task</c>.</summary>
public sealed record CreatedTaskResult(Guid Id, string Title, DateOnly? DueDate, string List);

/// <summary>Result of <c>delete_task</c>: the card is shown, nothing is deleted yet.</summary>
public sealed record DeleteResult(bool ConfirmationShown, bool Deleted);
