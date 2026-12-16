using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class ToolRunnerTests
{
    private readonly ServiceProvider _services = new ServiceCollection().AddScoped<Marker>().BuildServiceProvider();
    private readonly AssistantTurnContext _turn = new();
    private readonly CapturingLogger<ToolRunner> _logger = new();

    [Fact]
    public async Task RunAsync_ToolSucceeds_ReturnsItsResult()
    {
        var runner = CreateRunner();

        var result = await runner.RunAsync("test_tool", _ => Task.FromResult<object>("done"));

        Assert.Equal("done", result);
    }

    [Fact]
    public async Task RunAsync_SixthCall_RunsNothing()
    {
        var runner = CreateRunner();
        var runs = 0;

        object last = "";
        for (var i = 0; i < 6; i++)
        {
            last = await runner.RunAsync("test_tool", _ => Task.FromResult<object>(++runs));
        }

        Assert.Equal(5, runs);
        Assert.Equal(new ToolError("Tool limit reached. Answer now."), last);
    }

    [Fact]
    public async Task RunAsync_ExpectedError_ReturnsItsMessage()
    {
        var runner = CreateRunner();

        var result = await runner.RunAsync("test_tool", _ => throw new TaskListNotFoundException());

        Assert.Equal(new ToolError("List not found."), result);
    }

    [Fact]
    public async Task RunAsync_UnexpectedError_IsNotHidden()
    {
        var runner = CreateRunner();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunAsync("test_tool", _ => throw new InvalidOperationException("bug")));
    }

    [Fact]
    public async Task RunAsync_AccountDeleted_StopsTheTurn()
    {
        var runner = CreateRunner();

        await Assert.ThrowsAsync<AccountNotFoundException>(
            () => runner.RunAsync("test_tool", _ => throw new AccountNotFoundException(new InvalidOperationException())));
    }

    [Fact]
    public async Task RunAsync_TwoCalls_EachGetsItsOwnScope()
    {
        var runner = CreateRunner();

        var first = await runner.RunAsync("test_tool", s => Task.FromResult<object>(s.GetRequiredService<Marker>()));
        var second = await runner.RunAsync("test_tool", s => Task.FromResult<object>(s.GetRequiredService<Marker>()));

        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task RunAsync_ToolSucceeds_ReportsItToTheScreen()
    {
        var runner = CreateRunner();

        await runner.RunAsync("get_lists", _ => Task.FromResult<object>("done"));

        Assert.Equal([new ToolCalledEvent("get_lists", "succeeded")], _turn.Events);
    }

    [Fact]
    public async Task RunAsync_ToolAnswersWithAnError_ReportsFailed()
    {
        var runner = CreateRunner();

        await runner.RunAsync("get_tasks", _ => Task.FromResult<object>(new ToolError("bad value")));

        Assert.Equal([new ToolCalledEvent("get_tasks", "failed")], _turn.Events);
    }

    [Fact]
    public async Task RunAsync_UnexpectedError_ReportsFailed()
    {
        var runner = CreateRunner();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunAsync("get_tasks", _ => throw new InvalidOperationException("bug")));

        Assert.Equal([new ToolCalledEvent("get_tasks", "failed")], _turn.Events);
    }

    [Fact]
    public async Task RunAsync_AnyTool_LogsNameAndStatusButNoContent()
    {
        var runner = CreateRunner();

        await runner.RunAsync("get_lists", _ => Task.FromResult<object>("Secret list"));

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal("get_lists", entry.Property("Tool"));
        Assert.Equal("succeeded", entry.Property("Status"));
        Assert.DoesNotContain("Secret", entry.Message);
    }

    [Fact]
    public async Task RunAsync_WriteSucceeds_TellsTheScreenAndRemembersIt()
    {
        var runner = CreateRunner();

        await runner.RunAsync("complete_task", _ => Task.FromResult<object>("done"), changesData: true);

        Assert.Collection(
            _turn.Events,
            e => Assert.Equal(new ToolCalledEvent("complete_task", "succeeded"), e),
            e => Assert.Equal(["tasks", "lists"], Assert.IsType<DataChangedEvent>(e).Resources));
        Assert.Equal(["complete_task"], _turn.ActionsDone);
    }

    [Fact]
    public async Task RunAsync_WriteAnswersWithAnError_ChangesNothing()
    {
        var runner = CreateRunner();

        await runner.RunAsync("complete_task", _ => Task.FromResult<object>(new ToolError("bad id")), changesData: true);

        Assert.Equal([new ToolCalledEvent("complete_task", "failed")], _turn.Events);
        Assert.Empty(_turn.ActionsDone);
    }

    [Fact]
    public async Task RunAsync_WriteThrowsAnExpectedError_ChangesNothing()
    {
        var runner = CreateRunner();

        await runner.RunAsync("complete_task", _ => throw new TaskListNotFoundException(), changesData: true);

        Assert.Equal([new ToolCalledEvent("complete_task", "failed")], _turn.Events);
        Assert.Empty(_turn.ActionsDone);
    }

    [Fact]
    public async Task RunAsync_ReadTool_ChangesNothing()
    {
        var runner = CreateRunner();

        await runner.RunAsync("get_lists", _ => Task.FromResult<object>("done"));

        Assert.Equal([new ToolCalledEvent("get_lists", "succeeded")], _turn.Events);
        Assert.Empty(_turn.ActionsDone);
    }

    [Fact]
    public async Task RunAsync_WriteWithACountSucceeds_ReportsAndRemembersTheCount()
    {
        var runner = CreateRunner();

        await runner.RunAsync("create_tasks", _ => Task.FromResult<object>(new Counted(10)), changesData: true);

        Assert.Equal(new ToolCalledEvent("create_tasks", "succeeded", 10), _turn.Events.First());
        Assert.Equal(["create_tasks:10"], _turn.ActionsDone);
    }

    [Fact]
    public async Task RunAsync_WriteWithACountFails_HasNoCount()
    {
        var runner = CreateRunner();

        await runner.RunAsync("create_tasks", _ => throw new TaskListNotFoundException(), changesData: true);

        Assert.Equal([new ToolCalledEvent("create_tasks", "failed")], _turn.Events);
        Assert.Empty(_turn.ActionsDone);
    }

    [Fact]
    public async Task RunAsync_ResultWithoutACount_HasNoCountInTheEventOrActions()
    {
        var runner = CreateRunner();

        await runner.RunAsync("create_task", _ => Task.FromResult<object>("done"), changesData: true);

        Assert.Null(Assert.IsType<ToolCalledEvent>(_turn.Events.First()).Count);
        Assert.Equal(["create_task"], _turn.ActionsDone);
    }

    private ToolRunner CreateRunner() =>
        new(_services.GetRequiredService<IServiceScopeFactory>(), _turn, _logger);

    private sealed class Marker;

    private sealed record Counted(int Count) : ICountedToolResult;
}
