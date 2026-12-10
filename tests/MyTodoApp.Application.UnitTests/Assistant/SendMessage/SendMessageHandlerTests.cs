using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Application.UnitTests.Assistant.SendMessage;

public sealed class SendMessageHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly FixedAccess _access = new();

    private readonly AssistantTurnContext _turnContext = new();
    private readonly CapturingLogger<SendMessageHandler> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_AllChecksPass_StoresARunningTurnWithTheMessage()
    {
        var userId = await _database.AddUserAsync(Ct);
        var command = Command("  Add milk  ");

        await HandleAsync(userId, command);

        var turn = Assert.Single(await TurnsOfAsync(userId));
        Assert.Equal(command.ClientMessageId, turn.ClientMessageId);
        Assert.Equal("Add milk", turn.UserText);
        Assert.Equal(AssistantTurnStatus.Running, turn.Status);
        Assert.Equal(_database.Time.GetUtcNow().UtcDateTime, turn.CreatedAt);
    }

    [Fact]
    public async Task HandleAsync_UnknownTimeZone_ThrowsValidationAndStoresNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(userId, Command("Hi") with { TimeZone = "Mars/Olympus" }));

        Assert.Equal("timeZone", exception.Field);
        Assert.Empty(await TurnsOfAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_NotAllowed_ThrowsForbiddenAndStoresNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        _access.Allowed = false;

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => HandleAsync(userId, Command("Hi")));

        Assert.Equal("The assistant is not available for your account.", exception.Message);
        Assert.Empty(await TurnsOfAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_SameClientMessageIdAgain_ThrowsAlreadySentAndRunsNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var command = Command("Add milk");
        await AddTurnAsync(userId, command.ClientMessageId, AssistantTurnStatus.Completed, minutesAgo: 5);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, command));

        Assert.Equal("This message was already sent.", exception.Message);
        Assert.Single(await TurnsOfAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_AnotherTurnStillRunning_ThrowsStillAnswering()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, Guid.CreateVersion7(), AssistantTurnStatus.Running, minutesAgo: 1);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId, Command("Hi")));

        Assert.Equal("The assistant is still answering.", exception.Message);
        Assert.Single(await TurnsOfAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_RunningTurnOlderThanTwoMinutes_InterruptsItAndStoresTheNewOne()
    {
        var userId = await _database.AddUserAsync(Ct);
        var stuck = await AddTurnAsync(userId, Guid.CreateVersion7(), AssistantTurnStatus.Running, minutesAgo: 3);

        await HandleAsync(userId, Command("Hi"));

        var turns = await TurnsOfAsync(userId);
        Assert.Equal(AssistantTurnStatus.Interrupted, turns.Single(t => t.Id == stuck.Id).Status);
        Assert.Equal(AssistantTurnStatus.Running, turns.Single(t => t.Id != stuck.Id).Status);
    }

    [Fact]
    public async Task HandleAsync_UserAllowanceUsedUp_ThrowsUserLimit()
    {
        var userId = await _database.AddUserAsync(Ct);
        _access.Limits = new AssistantLimits(UserNanoUsd: 1_000, AppNanoUsd: 1_000_000);
        await SetUsageAsync(userId, userNanoUsd: 1_000, appNanoUsd: 1_000);

        var exception = await Assert.ThrowsAsync<AssistantLimitReachedException>(() => HandleAsync(userId, Command("Hi")));

        Assert.Equal(AssistantLimit.User, exception.Limit);
        Assert.Empty(await TurnsOfAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_AppLimitUsedUp_ThrowsAppLimit()
    {
        var userId = await _database.AddUserAsync(Ct);
        _access.Limits = new AssistantLimits(UserNanoUsd: 1_000, AppNanoUsd: 5_000);
        await SetUsageAsync(userId, userNanoUsd: 0, appNanoUsd: 5_000);

        var exception = await Assert.ThrowsAsync<AssistantLimitReachedException>(() => HandleAsync(userId, Command("Hi")));

        Assert.Equal(AssistantLimit.App, exception.Limit);
    }

    [Fact]
    public async Task HandleAsync_BlankMessage_ThrowsValidationAndStoresNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(() => HandleAsync(userId, Command("   ")));

        Assert.Equal("message", exception.Field);
        Assert.Empty(await TurnsOfAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_TwentyFiveTurnsAlready_TrimsToTwentyFiveIncludingTheNewOne()
    {
        var userId = await _database.AddUserAsync(Ct);
        for (var i = 25; i >= 1; i--)
        {
            await AddTurnAsync(userId, Guid.CreateVersion7(), AssistantTurnStatus.Completed, minutesAgo: i + 10);
        }

        var command = Command("The newest");
        await HandleAsync(userId, command);

        var turns = await TurnsOfAsync(userId);
        Assert.Equal(25, turns.Count);
        Assert.Contains(turns, t => t.ClientMessageId == command.ClientMessageId);
    }

    [Fact]
    public async Task Stream_Answer_PassesItOnStoresCompletedThenSendsDone()
    {
        var userId = await _database.AddUserAsync(Ct);
        var engine = new FakeEngine(new TextDeltaEvent("Hel"), new TextDeltaEvent("lo!"));

        var events = await RunAsync(userId, Command("Hi"), engine, Ct);

        var turn = Assert.Single(await TurnsOfAsync(userId));
        Assert.Equal([new TextDeltaEvent("Hel"), new TextDeltaEvent("lo!"), new DoneEvent(turn.Id)], events);
        Assert.Equal(AssistantTurnStatus.Completed, turn.Status);
        Assert.Equal("Hello!", turn.AssistantText);
    }

    [Fact]
    public async Task Stream_AnyTurn_GivesTheEngineTheHistoryTheTrimmedMessageAndTheTimeZone()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, Guid.CreateVersion7(), AssistantTurnStatus.Completed, minutesAgo: 5);
        var engine = new FakeEngine();

        await RunAsync(userId, Command("  Add milk  "), engine, Ct);

        Assert.Equal([ChatRole.User, ChatRole.Assistant], engine.History!.Select(m => m.Role));
        Assert.Equal("Add milk", engine.Message);
        Assert.Equal("Europe/Paris", _turnContext.TimeZone);
    }

    [Fact]
    public async Task Stream_EngineReportsAnError_StoresFailedWithTheTextSoFarAndSendsNoDone()
    {
        var userId = await _database.AddUserAsync(Ct);
        var error = new ErrorEvent("Something went wrong", "Anything already done stays done. Please try again.");
        var engine = new FakeEngine(new TextDeltaEvent("I'll add "), error);

        var events = await RunAsync(userId, Command("Add milk"), engine, Ct);

        Assert.Equal([new TextDeltaEvent("I'll add "), error], events);
        var turn = Assert.Single(await TurnsOfAsync(userId));
        Assert.Equal(AssistantTurnStatus.Failed, turn.Status);
        Assert.Equal("I'll add ", turn.AssistantText);
    }

    [Fact]
    public async Task Stream_ToolsWroteAndAskedToDelete_StoresTheActionsAndTheTask()
    {
        var userId = await _database.AddUserAsync(Ct);
        var taskId = Guid.CreateVersion7();
        var engine = new FakeEngine(new DataChangedEvent(["tasks", "lists"]), new TextDeltaEvent("Done."))
        {
            WhileRunning = turn =>
            {
                turn.ActionsDone.Add("create_task");
                turn.ConfirmTaskId = taskId;
            },
        };

        await RunAsync(userId, Command("Add milk, delete bread"), engine, Ct);

        var stored = Assert.Single(await TurnsOfAsync(userId));
        Assert.Equal("create_task", stored.ActionsDone);
        Assert.Equal(taskId, stored.ConfirmTaskId);
    }

    [Fact]
    public async Task Stream_AfterAWrite_IsSavedBeforeTheTurnEnds()
    {
        var userId = await _database.AddUserAsync(Ct);
        AssistantTurn? seenMidTurn = null;
        var engine = new FakeEngine(new DataChangedEvent(["tasks", "lists"]), new TextDeltaEvent("Done."))
        {
            WhileRunning = turn => turn.ActionsDone.Add("create_task"),
            AfterFirstEvent = async () => seenMidTurn = Assert.Single(await TurnsOfAsync(userId)),
        };

        await RunAsync(userId, Command("Add milk"), engine, Ct);

        Assert.Equal("create_task", seenMidTurn!.ActionsDone);
        Assert.Equal(AssistantTurnStatus.Running, seenMidTurn.Status);
    }

    [Fact]
    public async Task Stream_Cancelled_StoresInterruptedWithWhatWasDoneAndThrows()
    {
        var userId = await _database.AddUserAsync(Ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var engine = new FakeEngine(new TextDeltaEvent("Adding "), new DataChangedEvent(["tasks", "lists"]))
        {
            WhileRunning = turn => turn.ActionsDone.Add("create_task"),
            WaitForCancellationAtTheEnd = true,
        };

        var run = RunAsync(userId, Command("Add milk"), engine, stop.Token);
        await engine.Waiting.Task;
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        var turn = Assert.Single(await TurnsOfAsync(userId));
        Assert.Equal(AssistantTurnStatus.Interrupted, turn.Status);
        Assert.Equal("Adding ", turn.AssistantText);
        Assert.Equal("create_task", turn.ActionsDone);
    }

    [Fact]
    public async Task Stream_TurnDeletedMeanwhile_LogsItAndStillEnds()
    {
        var userId = await _database.AddUserAsync(Ct);
        var engine = new FakeEngine(new TextDeltaEvent("Hi"))
        {
            AfterFirstEvent = async () =>
            {
                await using var other = _database.CreateContext();
                await other.AssistantTurns.Where(t => t.UserId == userId).ExecuteDeleteAsync(Ct);
            },
        };

        var events = await RunAsync(userId, Command("Hi"), engine, Ct);

        Assert.IsType<DoneEvent>(events[^1]);
        Assert.Empty(await TurnsOfAsync(userId));
        Assert.Contains(_logger.Entries, e => e.Message.StartsWith("Saving assistant turn", StringComparison.Ordinal));
    }

    private static SendMessageCommand Command(string message) => new(Guid.CreateVersion7(), message, "Europe/Paris");

    // Only the checks and the stored turn: the stream is not read.
    private async Task HandleAsync(Guid userId, SendMessageCommand command)
    {
        await using var context = _database.CreateContext();
        await CreateHandler(context, userId, new FakeEngine()).HandleAsync(command, Ct);
    }

    // The whole turn: the checks, then every event of the stream.
    private async Task<List<AssistantEvent>> RunAsync(
        Guid userId, SendMessageCommand command, FakeEngine engine, CancellationToken token)
    {
        await using var context = _database.CreateContext();
        engine.TurnContext = _turnContext;
        var stream = await CreateHandler(context, userId, engine).HandleAsync(command, token);

        var events = new List<AssistantEvent>();
        await foreach (var assistantEvent in stream.WithCancellation(token))
        {
            events.Add(assistantEvent);
        }

        return events;
    }

    private SendMessageHandler CreateHandler(AppDbContext context, Guid userId, FakeEngine engine) =>
        new(context, new FakeCurrentUser(userId), _access, engine, _turnContext, _database.Time, _logger);

    private async Task<AssistantTurn> AddTurnAsync(
        Guid userId, Guid clientMessageId, AssistantTurnStatus status, int minutesAgo)
    {
        var turn = AssistantTurn.Start(
            userId, clientMessageId, "Earlier", _database.Time.GetUtcNow().AddMinutes(-minutesAgo));
        if (status != AssistantTurnStatus.Running)
        {
            turn.Finish(status);
        }

        await using var context = _database.CreateContext();
        context.AssistantTurns.Add(turn);
        await context.SaveChangesAsync(Ct);
        return turn;
    }

    private async Task<List<AssistantTurn>> TurnsOfAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        return await context.AssistantTurns.Where(t => t.UserId == userId).ToListAsync(Ct);
    }

    // This month's usage rows with the given costs (the budget's SQL is the only other way to change them).
    private async Task SetUsageAsync(Guid userId, long userNanoUsd, long appNanoUsd)
    {
        await using var context = _database.CreateContext();
        var now = _database.Time.GetUtcNow();
        context.AddRange(AssistantUsage.Start(userId, now), AssistantAppUsage.Start(now));
        await context.SaveChangesAsync(Ct);
        await context.AssistantUsage.ExecuteUpdateAsync(s => s.SetProperty(u => u.CostNanoUsd, userNanoUsd), Ct);
        await context.AssistantAppUsage.ExecuteUpdateAsync(s => s.SetProperty(a => a.CostNanoUsd, appNanoUsd), Ct);
    }

    /// <summary>A pretend engine: yields the given events, and can act like the tools while it runs.</summary>
    private sealed class FakeEngine(params AssistantEvent[] events) : IAssistantEngine
    {
        public AssistantTurnContext? TurnContext { get; set; }

        public Action<AssistantTurnContext>? WhileRunning { get; init; }

        public Func<Task>? AfterFirstEvent { get; init; }

        public bool WaitForCancellationAtTheEnd { get; init; }

        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<ChatMessage>? History { get; private set; }

        public string? Message { get; private set; }

        public async IAsyncEnumerable<AssistantEvent> RunAsync(
            IReadOnlyList<ChatMessage> history, string message, [EnumeratorCancellation] CancellationToken ct)
        {
            History = history;
            Message = message;
            await Task.Yield();
            if (TurnContext is not null)
            {
                WhileRunning?.Invoke(TurnContext);
            }

            for (var i = 0; i < events.Length; i++)
            {
                yield return events[i];
                if (i == 0 && AfterFirstEvent is not null)
                {
                    await AfterFirstEvent();
                }
            }

            if (WaitForCancellationAtTheEnd)
            {
                Waiting.SetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
        }
    }

    private sealed class FixedAccess : IAssistantAccess
    {
        public bool Allowed { get; set; } = true;

        public AssistantLimits Limits { get; set; } = new(2_000_000_000, 10_000_000_000);

        public bool IsAllowed(Guid userId) => Allowed;

        public AssistantLimits LimitsFor(Guid userId) => Limits;
    }
}
