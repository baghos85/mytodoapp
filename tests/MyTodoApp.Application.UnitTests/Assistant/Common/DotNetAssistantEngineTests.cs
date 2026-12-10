using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class DotNetAssistantEngineTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly CapturingLogger<DotNetAssistantEngine> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task RunAsync_ModelAnswersWithText_StreamsIt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient(new ChatMessage(ChatRole.Assistant, "Hello!"));

        var events = await RunAsync(userId, model, "Hi", Ct);

        Assert.Equal([new TextDeltaEvent("Hello!")], events);
    }

    [Fact]
    public async Task RunAsync_AnyTurn_SendsPromptHistoryAndMessageInOrder()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient(new ChatMessage(ChatRole.Assistant, "Fine."));
        ChatMessage[] history =
        [
            new(ChatRole.User, "Earlier question"),
            new(ChatRole.Assistant, "Earlier answer"),
        ];

        await RunAsync(userId, model, "How are you?", Ct, history);

        var sent = Assert.Single(model.Requests);
        Assert.Equal([ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.User], sent.Select(m => m.Role));
        Assert.EndsWith("Today is Friday, 2026-11-27 (time zone Europe/Paris).", sent[0].Text);
        Assert.Equal(["Earlier question", "Earlier answer", "How are you?"], sent.Skip(1).Select(m => m.Text));
    }

    [Fact]
    public async Task RunAsync_AnyTurn_OffersTheToolsWithItsLimits()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient(new ChatMessage(ChatRole.Assistant, "Fine."));

        await RunAsync(userId, model, "Hi", Ct);

        var options = Assert.Single(model.Options);
        Assert.Equal(6, options!.Tools!.Count);
        Assert.Equal(1_000, options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.None, options.Reasoning!.Effort);
    }

    [Fact]
    public async Task RunAsync_TurnWithATool_EveryModelCallCarriesTheUserId()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient(
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "get_lists")]),
            new ChatMessage(ChatRole.Assistant, "You have one list."));

        await RunAsync(userId, model, "Which lists do I have?", Ct);

        Assert.Equal(2, model.Options.Count);
        Assert.All(model.Options, options => Assert.Equal(userId, AssistantChatOptions.GetUserId(options)));
    }

    [Fact]
    public async Task RunAsync_ModelUsesATool_ReportsItBeforeTheAnswer()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient(
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "get_lists")]),
            new ChatMessage(ChatRole.Assistant, "You have one list."));

        var events = await RunAsync(userId, model, "Which lists do I have?", Ct);

        Assert.Equal(
            [new ToolCalledEvent("get_lists", "succeeded"), new TextDeltaEvent("You have one list.")],
            events);
    }

    [Fact]
    public async Task RunAsync_ModelFailsAfterAWrite_KeepsTheWriteAndEndsWithOneError()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Pay rent");
        var call = new FunctionCallContent(
            "call-1", "complete_task", new Dictionary<string, object?> { ["taskId"] = task.Id.ToString() });
        var model = new FakeChatClient(new ChatMessage(ChatRole.Assistant, [call]))
        {
            FailWhenDone = new InvalidOperationException("Secret: Pay rent"),
        };

        var events = await RunAsync(userId, model, "I paid the rent", Ct);

        Assert.Collection(
            events,
            e => Assert.Equal(new ToolCalledEvent("complete_task", "succeeded"), e),
            e => Assert.IsType<DataChangedEvent>(e),
            e => Assert.Equal(
                new ErrorEvent("Something went wrong", "Anything already done stays done. Please try again."), e));
        Assert.True((await _database.FindTaskAsync(task.Id, Ct))!.IsCompleted);
    }

    [Fact]
    public async Task RunAsync_ModelFails_LogsTheTypeButNoContent()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient { FailWhenDone = new InvalidOperationException("Secret: Pay rent") };

        await RunAsync(userId, model, "Secret question", Ct);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal("InvalidOperationException", entry.Property("ExceptionType"));
        Assert.DoesNotContain("Secret", entry.Message);
    }

    [Fact]
    public async Task RunAsync_ProviderBusy_EndsWithTheBusyError()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient { FailWhenDone = new AssistantBusyException(new HttpRequestException("Secret")) };

        var events = await RunAsync(userId, model, "Hi", Ct);

        Assert.Equal([new ErrorEvent("The assistant is busy", "Please try again in a minute.")], events);
        Assert.Equal(LogLevel.Information, Assert.Single(_logger.Entries).Level);
    }

    [Fact]
    public async Task RunAsync_LimitReached_EndsWithTheLimitTextAndNoErrorLog()
    {
        var userId = await _database.AddUserAsync(Ct);
        var limit = new AssistantLimitReachedException(AssistantLimit.User, new DateOnly(2026, 11, 1));
        var model = new FakeChatClient { FailWhenDone = limit };

        var events = await RunAsync(userId, model, "Hi", Ct);

        Assert.Equal([new ErrorEvent("Monthly limit reached", limit.Message)], events);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
    }

    [Fact]
    public async Task RunAsync_InputTooLarge_EndsWithTheTooMuchError()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient { FailWhenDone = new AssistantInputTooLargeException() };

        var events = await RunAsync(userId, model, "Hi", Ct);

        Assert.Equal([new ErrorEvent("That is too much at once", "Clear the conversation or ask for less.")], events);
        Assert.Equal(LogLevel.Information, Assert.Single(_logger.Entries).Level);
    }

    [Fact]
    public async Task RunAsync_StoppedWhenTheTimeLimitIsAlsoOver_ThrowsBecauseStopWins()
    {
        var userId = await _database.AddUserAsync(Ct);
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RunAsync(userId, new ScriptedChatClient(), "[slow]", stop.Token, timeLimitSeconds: 0));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task RunAsync_ModelTakesLongerThanTheTimeLimit_EndsWithTookTooLong()
    {
        var userId = await _database.AddUserAsync(Ct);

        // A limit of 0 seconds and a model that waits until it is cancelled: no real waiting (SPEC 11.16).
        var events = await RunAsync(userId, new ScriptedChatClient(), "[slow]", Ct, timeLimitSeconds: 0);

        Assert.Equal([new ErrorEvent("That took too long", "Anything already done stays done. Please try again.")], events);
        Assert.Equal(LogLevel.Information, Assert.Single(_logger.Entries).Level);
    }

    [Fact]
    public async Task RunAsync_StoppedDuringASlowCall_ThrowsInsteadOfAnError()
    {
        var userId = await _database.AddUserAsync(Ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var run = RunAsync(userId, new ScriptedChatClient(), "[slow]", stop.Token);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task RunAsync_Cancelled_ThrowsInsteadOfAnError()
    {
        var userId = await _database.AddUserAsync(Ct);
        var model = new FakeChatClient(new ChatMessage(ChatRole.Assistant, "Too late."));
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(userId, model, "Hi", stop.Token));
    }

    private async Task<List<AssistantEvent>> RunAsync(
        Guid userId,
        IChatClient model,
        string message,
        CancellationToken ct,
        IReadOnlyList<ChatMessage>? history = null,
        int timeLimitSeconds = 60)
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddApplication()
            .AddSingleton<TimeProvider>(_database.Time)
            .AddScoped<IAppDbContext>(_ => _database.CreateContext())
            .AddScoped<ICurrentUser>(_ => new FakeCurrentUser(userId))
            .BuildServiceProvider();
        await using var request = services.CreateAsyncScope();
        var turn = request.ServiceProvider.GetRequiredService<AssistantTurnContext>();
        turn.TimeZone = "Europe/Paris";

        using var chat = model.AsBuilder().UseFunctionInvocation().Build();
        var engine = new DotNetAssistantEngine(
            chat,
            request.ServiceProvider.GetRequiredService<TaskTools>(),
            turn,
            request.ServiceProvider.GetRequiredService<ICurrentUser>(),
            Options.Create(new AssistantOptions { TurnTimeoutSeconds = timeLimitSeconds }),
            _database.Time,
            _logger);

        var events = new List<AssistantEvent>();
        await foreach (var assistantEvent in engine.RunAsync(history ?? [], message, ct))
        {
            events.Add(assistantEvent);
        }

        return events;
    }
}
