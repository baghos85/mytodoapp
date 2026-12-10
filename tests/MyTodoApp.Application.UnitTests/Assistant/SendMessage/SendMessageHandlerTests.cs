using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.SendMessage;

public sealed class SendMessageHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly FixedAccess _access = new();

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

    private static SendMessageCommand Command(string message) => new(Guid.CreateVersion7(), message, "Europe/Paris");

    private async Task HandleAsync(Guid userId, SendMessageCommand command)
    {
        await using var context = _database.CreateContext();
        var handler = new SendMessageHandler(
            context,
            new FakeCurrentUser(userId),
            _access,
            _database.Time,
            new CapturingLogger<SendMessageHandler>());
        await handler.HandleAsync(command, Ct);
    }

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

    private sealed class FixedAccess : IAssistantAccess
    {
        public bool Allowed { get; set; } = true;

        public AssistantLimits Limits { get; set; } = new(2_000_000_000, 10_000_000_000);

        public bool IsAllowed(Guid userId) => Allowed;

        public AssistantLimits LimitsFor(Guid userId) => Limits;
    }
}
