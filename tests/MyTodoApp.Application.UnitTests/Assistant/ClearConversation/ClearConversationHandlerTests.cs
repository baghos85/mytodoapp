using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.ClearConversation;
using MyTodoApp.Application.UnitTests.Assistant.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.ClearConversation;

public sealed class ClearConversationHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_SeveralTurns_DeletesThemAll()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 10);
        await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Failed, minutesAgo: 5);
        await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Interrupted, minutesAgo: 1);

        await HandleAsync(userId);

        Assert.Empty(await _database.TurnIdsOfAsync(userId, Ct));
    }

    [Fact]
    public async Task HandleAsync_MoreThan25Turns_DeletesThemAll()
    {
        var userId = await _database.AddUserAsync(Ct);
        for (var i = 0; i < 27; i++)
        {
            await _database.AddTurnAsync(userId, Ct, minutesAgo: i + 1);
        }

        await HandleAsync(userId);

        Assert.Empty(await _database.TurnIdsOfAsync(userId, Ct));
    }

    [Fact]
    public async Task HandleAsync_NoTurns_Succeeds()
    {
        var userId = await _database.AddUserAsync(Ct);

        await HandleAsync(userId);

        Assert.Empty(await _database.TurnIdsOfAsync(userId, Ct));
    }

    [Fact]
    public async Task HandleAsync_TurnStillRunning_ThrowsStillAnsweringAndDeletesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 5);
        await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Running, minutesAgo: 1.99);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => HandleAsync(userId));

        Assert.Equal("The assistant is still answering.", exception.Message);
        Assert.Equal(2, (await _database.TurnIdsOfAsync(userId, Ct)).Count);
    }

    [Fact]
    public async Task HandleAsync_RunningTurnTwoMinutesOld_CountsAsCrashedAndIsDeleted()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 5);
        await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Running, minutesAgo: 2);

        await HandleAsync(userId);

        Assert.Empty(await _database.TurnIdsOfAsync(userId, Ct));
    }

    [Fact]
    public async Task HandleAsync_AnotherUserHasTurns_KeepsThem()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct);
        var others = await _database.AddTurnAsync(otherId, Ct);

        await HandleAsync(userId);

        Assert.Empty(await _database.TurnIdsOfAsync(userId, Ct));
        Assert.Equal([others.Id], await _database.TurnIdsOfAsync(otherId, Ct));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersTurnIsRunning_StillClearsMine()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct);
        await _database.AddTurnAsync(otherId, Ct, AssistantTurnStatus.Running);

        await HandleAsync(userId);

        Assert.Empty(await _database.TurnIdsOfAsync(userId, Ct));
        Assert.Single(await _database.TurnIdsOfAsync(otherId, Ct));
    }

    [Fact]
    public async Task HandleAsync_UsageThisMonth_IsNotReset()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct);
        await using (var context = _database.CreateContext())
        {
            context.AssistantUsage.Add(AssistantUsage.Start(userId, _database.Time.GetUtcNow()));
            await context.SaveChangesAsync(Ct);
            await context.AssistantUsage.ExecuteUpdateAsync(s => s.SetProperty(u => u.CostNanoUsd, 1_234), Ct);
        }

        await HandleAsync(userId);

        await using var check = _database.CreateContext();
        Assert.Equal(1_234, await check.AssistantUsage.Where(u => u.UserId == userId).Select(u => u.CostNanoUsd).SingleAsync(Ct));
    }

    private async Task HandleAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var handler = new ClearConversationHandler(context, new FakeCurrentUser(userId), _database.Time);
        await handler.HandleAsync(new ClearConversationCommand(), Ct);
    }
}
