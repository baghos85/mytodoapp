using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Tasks.CreateTasks;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// The assistant's real tools as the model sees them (names, descriptions and argument schemas from
/// <see cref="TaskTools"/>), but answered from an <see cref="EvalFixture"/> instead of the database. So a case shows what
/// the model chooses, and nothing is written anywhere. The answers have the shapes of the real results (SPEC 11.6).
/// </summary>
internal sealed class SimulatedTools
{
    private readonly EvalFixture _fixture;

    // The fixture's lists plus those create_list made in this case, so a new list can be used at once.
    private readonly List<FixtureList> _lists;
    private int _calls;
    private bool _deletionAsked;

    public SimulatedTools(EvalFixture fixture)
    {
        _fixture = fixture;
        _lists = [.. fixture.Lists];

        // The real tools, created only for their declarations: the wrapper below never calls them.
        var turn = new AssistantTurnContext { TimeZone = fixture.TimeZone };
        var noServices = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var real = new TaskTools(new ToolRunner(noServices, turn, NullLogger<ToolRunner>.Instance), turn);
        Tools = [.. real.CreateAITools().Cast<AIFunction>().Select(tool => new SimulatedTool(tool, this))];
    }

    /// <summary>The tools to put in <see cref="ChatOptions.Tools"/>.</summary>
    public IList<AITool> Tools { get; }

    /// <summary>The names of the real tools, without creating a fixture.</summary>
    public static IReadOnlyList<AIFunction> RealDeclarations() =>
        [.. new SimulatedTools(new EvalFixture(default, "UTC", [], [])).Tools.Cast<AIFunction>()];

    private object Answer(string tool, AIFunctionArguments args)
    {
        // The same limit as ToolRunner: a sixth call runs nothing (SPEC 11.6).
        if (++_calls > ToolRunner.MaxCallsPerTurn)
        {
            return new ToolError("Tool limit reached. Answer now.");
        }

        return tool switch
        {
            "get_lists" => GetLists(),
            "get_tasks" => GetTasks(Text(args, "view"), Text(args, "listId")),
            "create_task" => CreateTask(args),
            "create_tasks" => CreateTasks(args),
            "update_task" => UpdateTask(args),
            "complete_task" => FindOpenTask(Text(args, "taskId")) is { } error ? error : new OkResult(true),
            "delete_task" => DeleteTask(Text(args, "taskId")),
            "create_list" => CreateList(Text(args, "name")),
            _ => throw new InvalidOperationException($"No simulation for the tool {tool}."),
        };
    }

    private ListsResult GetLists() => new(
        [.. _lists.Select(list => new ListItem(
            list.Id, list.Name, list.IsInbox, _fixture.Tasks.Count(t => t.ListId == list.Id && !t.Done)))]);

    private object GetTasks(string? view, string? listId)
    {
        IEnumerable<FixtureTask> tasks;
        switch (view)
        {
            case "today":
                tasks = _fixture.Tasks.Where(t => !t.Done && t.DueDate <= _fixture.Today);
                break;
            case "upcoming":
                tasks = _fixture.Tasks.Where(t => !t.Done && t.DueDate > _fixture.Today);
                break;
            case "completed":
                tasks = _fixture.Tasks.Where(t => t.Done);
                break;
            case "list":
                if (!Guid.TryParse(listId, out var id))
                {
                    return new ToolError("listId is missing or not an id.");
                }

                if (_lists.All(l => l.Id != id))
                {
                    return new ToolError(new TaskListNotFoundException().Message);
                }

                tasks = _fixture.Tasks.Where(t => !t.Done && t.ListId == id);
                break;
            default:
                return new ToolError("view must be today, upcoming, completed or list.");
        }

        var all = tasks.ToList();
        return new TasksResult(
            [.. all.Take(TaskTools.MaxTasks).Select(ToItem)], More: all.Count > TaskTools.MaxTasks);
    }

    // The same checks, in the same order, as the real create_task (TaskTools.CreateTaskAsync).
    private object CreateTask(AIFunctionArguments args)
    {
        var title = Text(args, "title");
        if (string.IsNullOrWhiteSpace(title))
        {
            return new ToolError("title is missing.");
        }

        if (CheckListId(Text(args, "listId"), out var list) is { } listError)
        {
            return listError;
        }

        if (CheckDueDate(Text(args, "dueDate"), out var due) is { } dateError)
        {
            return dateError;
        }

        if (CheckPriority(Text(args, "priority")) is { } priorityError)
        {
            return priorityError;
        }

        return new CreatedTaskResult(
            Guid.CreateVersion7(), title.Trim(), due, (list ?? _lists.Single(l => l.IsInbox)).Name);
    }

    // The same checks as the real create_tasks (TaskTools.CreateTasksAsync, CreateTasksHandler): one error, nothing kept.
    private object CreateTasks(AIFunctionArguments args)
    {
        var titles = Titles(args);
        if (titles is not { Count: > 0 })
        {
            return new ToolError("titles is missing.");
        }

        if (CheckListId(Text(args, "listId"), out var list) is { } listError)
        {
            return listError;
        }

        if (CheckDueDate(Text(args, "dueDate"), out var due) is { } dateError)
        {
            return dateError;
        }

        if (CheckPriority(Text(args, "priority")) is { } priorityError)
        {
            return priorityError;
        }

        if (titles.Count > CreateTasksCommand.MaxTitles)
        {
            return new ToolError(CreateTasksHandler.TitleCountMessage);
        }

        var blank = titles.FindIndex(t => string.IsNullOrWhiteSpace(t) || t.Trim().Length > TodoTask.TitleMaxLength);
        if (blank >= 0)
        {
            return new ToolError($"Title {blank + 1}: The title must be between 1 and {TodoTask.TitleMaxLength} characters.");
        }

        var listName = (list ?? _lists.Single(l => l.IsInbox)).Name;
        return new CreatedTasksResult(
            [.. titles.Select(title => new CreatedTaskResult(Guid.CreateVersion7(), title!.Trim(), due, listName))]);
    }

    // The same checks as the real create_list (TaskTools.CreateListAsync, CreateTaskListHandler).
    private object CreateList(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new ToolError("name is missing.");
        }

        var trimmed = name.Trim();
        if (trimmed.Length > TaskList.NameMaxLength)
        {
            return new ToolError($"The name must be between 1 and {TaskList.NameMaxLength} characters.");
        }

        if (_lists.Count >= TaskList.MaxListsPerUser)
        {
            return new ToolError(TaskList.LimitReachedMessage);
        }

        // Case-insensitive, like the database collation (SPEC 10.4).
        if (_lists.Any(l => string.Equals(l.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return new ToolError(TaskList.DuplicateNameMessage);
        }

        var list = new FixtureList(Guid.CreateVersion7(), trimmed);
        _lists.Add(list);
        return new CreatedListResult(list.Id, list.Name);
    }

    // The same checks, in the same order, as the real update_task (TaskTools.UpdateTaskAsync).
    private object UpdateTask(AIFunctionArguments args)
    {
        if (!Guid.TryParse(Text(args, "taskId"), out _))
        {
            return new ToolError("taskId is missing or not an id.");
        }

        var listId = Text(args, "listId");
        if (listId is not null && !Guid.TryParse(listId, out _))
        {
            return new ToolError("listId is not an id.");
        }

        if (CheckDueDate(Text(args, "dueDate"), out var due) is { } dateError)
        {
            return dateError;
        }

        if (due is not null && args.TryGetValue("clearDueDate", out var clear) && IsTrue(clear))
        {
            return new ToolError("Give dueDate or clearDueDate, not both.");
        }

        if (CheckPriority(Text(args, "priority")) is { } priorityError)
        {
            return priorityError;
        }

        if (FindOpenTask(Text(args, "taskId")) is { } taskError)
        {
            return taskError;
        }

        return CheckListId(listId, out _) ?? (object)new OkResult(true);
    }

    /// <summary>No list id is fine (<paramref name="list"/> stays <c>null</c>); a bad or unknown one is an error.</summary>
    private ToolError? CheckListId(string? listId, out FixtureList? list)
    {
        list = null;
        if (listId is null)
        {
            return null;
        }

        if (!Guid.TryParse(listId, out var id))
        {
            return new ToolError("listId is not an id.");
        }

        list = _lists.FirstOrDefault(l => l.Id == id);
        return list is null ? new ToolError(new TaskListNotFoundException().Message) : null;
    }

    private static ToolError? CheckDueDate(string? dueDate, out DateOnly? due)
    {
        due = null;
        if (dueDate is null)
        {
            return null;
        }

        if (!DateOnly.TryParseExact(dueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return new ToolError("dueDate must be YYYY-MM-DD.");
        }

        due = parsed;
        return null;
    }

    private static ToolError? CheckPriority(string? priority) =>
        priority is null || priority.ToLowerInvariant() is "low" or "medium" or "high"
            ? null
            : new ToolError("priority must be low, medium or high.");

    private static bool IsTrue(object? value) => value switch
    {
        bool flag => flag,
        JsonElement { ValueKind: JsonValueKind.True } => true,
        _ => false,
    };

    private object DeleteTask(string? taskId)
    {
        if (FindOpenTask(taskId) is { } error)
        {
            return error;
        }

        if (_deletionAsked)
        {
            return new ToolError("Only one deletion at a time.");
        }

        _deletionAsked = true;
        return new DeleteResult(ConfirmationShown: true, Deleted: false);
    }

    /// <summary>An error result when the id is bad or unknown, otherwise <c>null</c>.</summary>
    private ToolError? FindOpenTask(string? taskId)
    {
        if (!Guid.TryParse(taskId, out var id))
        {
            return new ToolError("taskId is missing or not an id.");
        }

        return _fixture.Tasks.Any(t => t.Id == id) ? null : new ToolError(new TaskNotFoundException().Message);
    }

    private TaskItem ToItem(FixtureTask task) => new(
        task.Id,
        task.Title,
        task.DueDate,
        task.Priority,
        _lists.Single(l => l.Id == task.ListId).Name);

    // The model sends JSON: strings arrive as JsonElement (or string from tests). Anything else counts as missing.
    private static string? Text(AIFunctionArguments args, string name) =>
        args.TryGetValue(name, out var value)
            ? value switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
                _ => null,
            }
            : null;

    // An array of strings: JsonElement from the model, string[] from tests. Anything else counts as missing.
    private static List<string?>? Titles(AIFunctionArguments args) =>
        args.TryGetValue("titles", out var value)
            ? value switch
            {
                IEnumerable<string> texts => [.. texts],
                JsonElement { ValueKind: JsonValueKind.Array } json =>
                    [.. json.EnumerateArray().Select(t => t.ValueKind == JsonValueKind.String ? t.GetString() : null)],
                _ => null,
            }
            : null;

    private sealed class SimulatedTool(AIFunction real, SimulatedTools owner) : DelegatingAIFunction(real)
    {
        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            ValueTask.FromResult<object?>(owner.Answer(Name, arguments));
    }
}
