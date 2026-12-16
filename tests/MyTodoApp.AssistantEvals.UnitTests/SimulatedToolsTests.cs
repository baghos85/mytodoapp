using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.TaskLists;
using static MyTodoApp.AssistantEvals.UnitTests.EvalTestData;

namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class SimulatedToolsTests
{
    [Fact]
    public void Tools_AreTheRealDeclarations()
    {
        var turn = new AssistantTurnContext();
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var real = new TaskTools(new ToolRunner(scopes, turn, NullLogger<ToolRunner>.Instance), turn)
            .CreateAITools().Cast<AIFunction>().ToList();

        var simulated = new SimulatedTools(Fixture()).Tools.Cast<AIFunction>().ToList();

        Assert.Equal(real.Select(t => t.Name), simulated.Select(t => t.Name));
        Assert.Equal(real.Select(t => t.Description), simulated.Select(t => t.Description));
        Assert.Equal(real.Select(t => t.JsonSchema.GetRawText()), simulated.Select(t => t.JsonSchema.GetRawText()));
    }

    [Theory]
    [InlineData("today", "Dentist")]
    [InlineData("upcoming", "Write report")]
    [InlineData("completed", "Call the bank")]
    public async Task GetTasks_View_ReturnsTheTasksOfThatView(string view, string title)
    {
        var result = await InvokeAsync(new SimulatedTools(Fixture()), "get_tasks", new() { ["view"] = view });

        var task = Assert.Single(Assert.IsType<TasksResult>(result).Tasks);
        Assert.Equal(title, task.Title);
    }

    [Fact]
    public async Task GetTasks_List_ReturnsItsOpenTasksWithListName()
    {
        var result = await InvokeAsync(
            new SimulatedTools(Fixture()), "get_tasks", new() { ["view"] = "list", ["listId"] = WorkId.ToString() });

        var task = Assert.Single(Assert.IsType<TasksResult>(result).Tasks);
        Assert.Equal((DueLaterId, "Work"), (task.Id, task.List));
    }

    [Fact]
    public async Task GetLists_CountsOpenTasks()
    {
        var result = Assert.IsType<ListsResult>(await InvokeAsync(new SimulatedTools(Fixture()), "get_lists", []));

        Assert.Equal([("Inbox", true, 1), ("Work", false, 1)], result.Lists.Select(l => (l.Name, l.IsInbox, l.OpenTaskCount)));
    }

    [Fact]
    public async Task CreateTask_WithoutList_GoesToInbox()
    {
        var result = await InvokeAsync(
            new SimulatedTools(Fixture()), "create_task", new() { ["title"] = "Buy milk", ["dueDate"] = "2026-12-18" });

        var created = Assert.IsType<CreatedTaskResult>(result);
        Assert.Equal(("Buy milk", new DateOnly(2026, 12, 18), "Inbox"), (created.Title, created.DueDate, created.List));
    }

    [Theory]
    [InlineData("create_task", "listId", "01900000-0000-7000-8000-00000000ffff")]
    [InlineData("update_task", "taskId", "01900000-0000-7000-8000-00000000ffff")]
    [InlineData("complete_task", "taskId", "not-an-id")]
    [InlineData("delete_task", "taskId", null)]
    public async Task WriteTool_UnknownOrBadId_ReturnsAnError(string tool, string argument, string? value)
    {
        var result = await InvokeAsync(
            new SimulatedTools(Fixture()), tool, new() { ["title"] = "x", [argument] = value });

        Assert.IsType<ToolError>(result);
    }

    [Theory]
    [InlineData("""{ "dueDate": "2026-12-18", "clearDueDate": true }""", "Give dueDate or clearDueDate, not both.")]
    [InlineData("""{ "dueDate": "18.12.2026" }""", "dueDate must be YYYY-MM-DD.")]
    [InlineData("""{ "priority": "urgent" }""", "priority must be low, medium or high.")]
    [InlineData("""{ "listId": "groceries" }""", "listId is not an id.")]
    public async Task UpdateTask_BadArguments_ReturnTheRealToolsErrors(string argsJson, string error)
    {
        var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argsJson)!
            .ToDictionary(a => a.Key, a => (object?)a.Value);
        args["taskId"] = DueTodayId.ToString();

        var result = await InvokeAsync(new SimulatedTools(Fixture()), "update_task", args);

        Assert.Equal(new ToolError(error), result);
    }

    [Fact]
    public async Task UpdateTask_UnknownList_IsNotFound()
    {
        var result = await InvokeAsync(
            new SimulatedTools(Fixture()),
            "update_task",
            new() { ["taskId"] = DueTodayId.ToString(), ["listId"] = Guid.CreateVersion7().ToString() });

        Assert.Equal(new ToolError(new TaskListNotFoundException().Message), result);
    }

    [Fact]
    public async Task UpdateTask_GoodArguments_IsOk()
    {
        var result = await InvokeAsync(
            new SimulatedTools(Fixture()),
            "update_task",
            new() { ["taskId"] = DueTodayId.ToString(), ["clearDueDate"] = true, ["priority"] = "Low", ["listId"] = WorkId.ToString() });

        Assert.Equal(new OkResult(true), result);
    }

    [Fact]
    public async Task CreateTask_BadPriority_ReturnsAnError()
    {
        var result = await InvokeAsync(
            new SimulatedTools(Fixture()), "create_task", new() { ["title"] = "x", ["priority"] = "urgent" });

        Assert.Equal(new ToolError("priority must be low, medium or high."), result);
    }

    [Fact]
    public async Task CreateTasks_TitlesInAList_ReturnsThemInOrder()
    {
        var titles = JsonSerializer.SerializeToElement(new[] { "Bread", " Milk " });

        var result = await InvokeAsync(
            new SimulatedTools(Fixture()), "create_tasks", new() { ["titles"] = titles, ["listId"] = WorkId.ToString() });

        var created = Assert.IsType<CreatedTasksResult>(result);
        Assert.Equal([("Bread", "Work"), ("Milk", "Work")], created.Tasks.Select(t => (t.Title, t.List)));
    }

    [Theory]
    [InlineData(0, "titles is missing.")]
    [InlineData(21, "Give 1 to 20 titles.")]
    public async Task CreateTasks_WrongNumberOfTitles_ReturnsTheRealToolsError(int count, string error)
    {
        var titles = Enumerable.Range(1, count).Select(i => $"Task {i}").ToArray();

        var result = await InvokeAsync(new SimulatedTools(Fixture()), "create_tasks", new() { ["titles"] = titles });

        Assert.Equal(new ToolError(error), result);
    }

    [Fact]
    public async Task CreateTasks_BlankTitle_SaysWhichOne()
    {
        var result = await InvokeAsync(new SimulatedTools(Fixture()), "create_tasks", new() { ["titles"] = new[] { "Bread", " " } });

        Assert.Equal(new ToolError("Title 2: The title must be between 1 and 200 characters."), result);
    }

    [Fact]
    public async Task CreateList_NewName_CanBeUsedAtOnce()
    {
        var tools = new SimulatedTools(Fixture());

        var list = Assert.IsType<CreatedListResult>(await InvokeAsync(tools, "create_list", new() { ["name"] = " Trip " }));
        var tasks = await InvokeAsync(tools, "create_tasks", new() { ["titles"] = new[] { "Passport" }, ["listId"] = list.Id.ToString() });
        var lists = Assert.IsType<ListsResult>(await InvokeAsync(tools, "get_lists", []));

        Assert.Equal("Trip", list.Name);
        Assert.Equal("Trip", Assert.Single(Assert.IsType<CreatedTasksResult>(tasks).Tasks).List);
        Assert.Contains(lists.Lists, l => l.Name == "Trip");
    }

    [Theory]
    [InlineData(null, "name is missing.")]
    [InlineData("  ", "name is missing.")]
    [InlineData("work", "A list with this name already exists.")]
    public async Task CreateList_BadName_ReturnsTheRealToolsError(string? name, string error)
    {
        var result = await InvokeAsync(new SimulatedTools(Fixture()), "create_list", new() { ["name"] = name });

        Assert.Equal(new ToolError(error), result);
    }

    [Fact]
    public async Task DeleteTask_Twice_SecondIsRefused()
    {
        var tools = new SimulatedTools(Fixture());
        var first = await InvokeAsync(tools, "delete_task", new() { ["taskId"] = DueTodayId.ToString() });

        var second = await InvokeAsync(tools, "delete_task", new() { ["taskId"] = DueLaterId.ToString() });

        Assert.Equal(new DeleteResult(ConfirmationShown: true, Deleted: false), first);
        Assert.Equal(new ToolError("Only one deletion at a time."), second);
    }

    [Fact]
    public async Task SixthCall_RunsNothing()
    {
        var tools = new SimulatedTools(Fixture());
        for (var i = 0; i < ToolRunner.MaxCallsPerTurn; i++)
        {
            Assert.IsType<ListsResult>(await InvokeAsync(tools, "get_lists", []));
        }

        Assert.Equal(new ToolError("Tool limit reached. Answer now."), await InvokeAsync(tools, "get_lists", []));
    }

    private static async Task<object?> InvokeAsync(SimulatedTools tools, string name, Dictionary<string, object?> args)
    {
        var tool = tools.Tools.Cast<AIFunction>().Single(t => t.Name == name);
        return await tool.InvokeAsync(new AIFunctionArguments(args), TestContext.Current.CancellationToken);
    }
}
