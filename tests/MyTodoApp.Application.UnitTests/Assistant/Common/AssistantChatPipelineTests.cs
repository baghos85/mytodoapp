using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantChatPipelineTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Create_Always_UsesTheSafeSettings()
    {
        using var pipeline = AssistantChatPipeline.Create(new FakeChatClient());

        var functions = pipeline.GetService<FunctionInvokingChatClient>();

        Assert.NotNull(functions);
        Assert.Equal(0, functions.MaximumConsecutiveErrorsPerRequest);
        Assert.Equal(6, functions.MaximumIterationsPerRequest);
        Assert.False(functions.AllowConcurrentInvocation);
        Assert.False(functions.IncludeDetailedErrors);
    }

    [Fact]
    public async Task Create_ToolThrows_RunsItOnceAndEndsTheTurn()
    {
        var runs = 0;
        var tool = AIFunctionFactory.Create(string () => { runs++; throw new InvalidOperationException("bug"); }, "broken");
        var model = new FakeChatClient(
            Ask("broken"),
            new ChatMessage(ChatRole.Assistant, "Let me try that again."));
        using var pipeline = AssistantChatPipeline.Create(model);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAllAsync(pipeline, tool));

        Assert.Equal(1, runs);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task Create_WrongArgumentType_RunsNothingAndEndsTheTurn()
    {
        var runs = 0;
        var tool = AIFunctionFactory.Create((string? title = null) => { runs++; return "ok"; }, "create_task");
        var call = new FunctionCallContent("call-1", "create_task", new Dictionary<string, object?> { ["title"] = 42 });
        var model = new FakeChatClient(new ChatMessage(ChatRole.Assistant, [call]));
        using var pipeline = AssistantChatPipeline.Create(model);

        await Assert.ThrowsAsync<ArgumentException>(() => ReadAllAsync(pipeline, tool));

        Assert.Equal(0, runs);
    }

    [Fact]
    public async Task Create_UnknownToolForever_StopsAfterSevenModelCalls()
    {
        var tool = AIFunctionFactory.Create(() => "ok", "get_lists");
        var model = new FakeChatClient([.. Enumerable.Range(0, 20).Select(_ => Ask("no_such_tool"))]);
        using var pipeline = AssistantChatPipeline.Create(model);

        await ReadAllAsync(pipeline, tool);

        Assert.Equal(7, model.Requests.Count);
    }

    [Fact]
    public async Task Engine_ToolFailsUnexpectedly_ReportsTheToolThenOneError()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddApplication()
            .AddSingleton<TimeProvider>(new FixedTimeProvider())
            .AddScoped<IAppDbContext>(_ => throw new InvalidOperationException("The database is down."))
            .AddScoped<ICurrentUser>(_ => new FakeCurrentUser(Guid.NewGuid()))
            .BuildServiceProvider();
        await using var request = services.CreateAsyncScope();
        var turn = request.ServiceProvider.GetRequiredService<AssistantTurnContext>();
        turn.TimeZone = "Europe/Paris";
        var model = new FakeChatClient(Ask("get_lists"), new ChatMessage(ChatRole.Assistant, "Never asked."));
        using var pipeline = AssistantChatPipeline.Create(model);
        var engine = new DotNetAssistantEngine(
            pipeline,
            request.ServiceProvider.GetRequiredService<TaskTools>(),
            turn,
            request.ServiceProvider.GetRequiredService<ICurrentUser>(),
            Options.Create(new AssistantOptions()),
            new FixedTimeProvider(),
            new CapturingLogger<DotNetAssistantEngine>());

        var events = new List<AssistantEvent>();
        await foreach (var assistantEvent in engine.RunAsync([], "Which lists do I have?", Ct))
        {
            events.Add(assistantEvent);
        }

        Assert.Equal(
            [
                new ToolCalledEvent("get_lists", "failed"),
                new ErrorEvent("Something went wrong", "Anything already done stays done. Please try again."),
            ],
            events);
        Assert.Single(model.Requests);
    }

    private static ChatMessage Ask(string toolName) =>
        new(ChatRole.Assistant, [new FunctionCallContent(Guid.NewGuid().ToString(), toolName)]);

    private static async Task ReadAllAsync(IChatClient pipeline, AITool tool)
    {
        var options = new ChatOptions { Tools = [tool] };
        await foreach (var _ in pipeline.GetStreamingResponseAsync([new(ChatRole.User, "Hi")], options, Ct))
        {
        }
    }
}
