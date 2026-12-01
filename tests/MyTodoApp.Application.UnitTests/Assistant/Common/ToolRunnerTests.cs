using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class ToolRunnerTests
{
    private readonly ServiceProvider _services = new ServiceCollection().AddScoped<Marker>().BuildServiceProvider();

    [Fact]
    public async Task RunAsync_ToolSucceeds_ReturnsItsResult()
    {
        var runner = CreateRunner();

        var result = await runner.RunAsync(_ => Task.FromResult<object>("done"));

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
            last = await runner.RunAsync(_ => Task.FromResult<object>(++runs));
        }

        Assert.Equal(5, runs);
        Assert.Equal(new ToolError("Tool limit reached. Answer now."), last);
    }

    [Fact]
    public async Task RunAsync_ExpectedError_ReturnsItsMessage()
    {
        var runner = CreateRunner();

        var result = await runner.RunAsync(_ => throw new TaskListNotFoundException());

        Assert.Equal(new ToolError("List not found."), result);
    }

    [Fact]
    public async Task RunAsync_UnexpectedError_IsNotHidden()
    {
        var runner = CreateRunner();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunAsync(_ => throw new InvalidOperationException("bug")));
    }

    [Fact]
    public async Task RunAsync_AccountDeleted_StopsTheTurn()
    {
        var runner = CreateRunner();

        await Assert.ThrowsAsync<AccountNotFoundException>(
            () => runner.RunAsync(_ => throw new AccountNotFoundException(new InvalidOperationException())));
    }

    [Fact]
    public async Task RunAsync_TwoCalls_EachGetsItsOwnScope()
    {
        var runner = CreateRunner();

        var first = await runner.RunAsync(s => Task.FromResult<object>(s.GetRequiredService<Marker>()));
        var second = await runner.RunAsync(s => Task.FromResult<object>(s.GetRequiredService<Marker>()));

        Assert.NotSame(first, second);
    }

    private ToolRunner CreateRunner() =>
        new(_services.GetRequiredService<IServiceScopeFactory>(), new AssistantTurnContext());

    private sealed class Marker;
}
