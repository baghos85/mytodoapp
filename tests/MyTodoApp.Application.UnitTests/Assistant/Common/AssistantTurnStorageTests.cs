using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantTurnStorageTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task SaveChangesAsync_FinishedTurn_ReadsBackTheSame()
    {
        var userId = await _database.AddUserAsync(Ct);
        var taskId = Guid.CreateVersion7();
        var turn = AssistantTurn.Start(userId, Guid.CreateVersion7(), "Add milk", _database.Time.GetUtcNow());
        turn.Record("Done.", ["create_task"], taskId);
        turn.Finish(AssistantTurnStatus.Completed);
        await SaveAsync(turn);

        await using var context = _database.CreateContext();
        var stored = await context.AssistantTurns.SingleAsync(t => t.Id == turn.Id, Ct);

        Assert.Equal(userId, stored.UserId);
        Assert.Equal(turn.ClientMessageId, stored.ClientMessageId);
        Assert.Equal("Add milk", stored.UserText);
        Assert.Equal("Done.", stored.AssistantText);
        Assert.Equal("create_task", stored.ActionsDone);
        Assert.Equal(taskId, stored.ConfirmTaskId);
        Assert.Equal(AssistantTurnStatus.Completed, stored.Status);
        Assert.Equal(turn.CreatedAt, stored.CreatedAt);
    }

    [Fact]
    public async Task SaveChangesAsync_SecondRunningTurnOfAUser_IsRejected()
    {
        var userId = await _database.AddUserAsync(Ct);
        await SaveAsync(Start(userId));

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Start(userId)));
    }

    [Fact]
    public async Task SaveChangesAsync_RunningTurnsOfTwoUsers_AreAllowed()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);

        await SaveAsync(Start(userId));
        await SaveAsync(Start(otherUserId));

        await using var context = _database.CreateContext();
        Assert.Equal(2, await context.AssistantTurns.CountAsync(Ct));
    }

    [Fact]
    public async Task SaveChangesAsync_NewTurnAfterAFinishedOne_IsAllowed()
    {
        var userId = await _database.AddUserAsync(Ct);
        var finished = Start(userId);
        finished.Finish(AssistantTurnStatus.Completed);
        await SaveAsync(finished);

        await SaveAsync(Start(userId));

        await using var context = _database.CreateContext();
        Assert.Equal(2, await context.AssistantTurns.CountAsync(t => t.UserId == userId, Ct));
    }

    [Fact]
    public async Task SaveChangesAsync_SameClientMessageIdTwice_IsRejected()
    {
        var userId = await _database.AddUserAsync(Ct);
        var clientMessageId = Guid.CreateVersion7();
        var first = AssistantTurn.Start(userId, clientMessageId, "Add milk", _database.Time.GetUtcNow());
        first.Finish(AssistantTurnStatus.Completed);
        await SaveAsync(first);

        var resend = AssistantTurn.Start(userId, clientMessageId, "Add milk", _database.Time.GetUtcNow());

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(resend));
    }

    private AssistantTurn Start(Guid userId) =>
        AssistantTurn.Start(userId, Guid.CreateVersion7(), "Hi", _database.Time.GetUtcNow());

    private async Task SaveAsync(AssistantTurn turn)
    {
        await using var context = _database.CreateContext();
        context.AssistantTurns.Add(turn);
        await context.SaveChangesAsync(Ct);
    }
}
