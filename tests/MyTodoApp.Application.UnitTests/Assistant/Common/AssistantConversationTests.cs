using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantConversationTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task TrimAsync_27Turns_DeletesTheTwoOldest()
    {
        var userId = await _database.AddUserAsync(Ct);
        var turns = await AddTurnsAsync(userId, 27);

        await TrimAsync(userId);

        Assert.Equal(turns.Skip(2).Select(t => t.Id), await TurnIdsOfAsync(userId));
    }

    [Fact]
    public async Task TrimAsync_25Turns_DeletesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnsAsync(userId, 25);

        await TrimAsync(userId);

        Assert.Equal(25, (await TurnIdsOfAsync(userId)).Count);
    }

    [Fact]
    public async Task TrimAsync_AnotherUserHasManyTurns_LeavesThemAlone()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        await AddTurnsAsync(userId, 26);
        await AddTurnsAsync(otherUserId, 30);

        await TrimAsync(userId);

        Assert.Equal(25, (await TurnIdsOfAsync(userId)).Count);
        Assert.Equal(30, (await TurnIdsOfAsync(otherUserId)).Count);
    }

    [Fact]
    public async Task DeleteAsync_TurnAlreadyGone_IsNotAnError()
    {
        var userId = await _database.AddUserAsync(Ct);
        var turns = await AddTurnsAsync(userId, 2);

        await DeleteAsync(userId, [turns[0].Id, Guid.CreateVersion7()]);

        Assert.Equal([turns[1].Id], await TurnIdsOfAsync(userId));
    }

    [Fact]
    public async Task DeleteAsync_AnotherUsersTurn_IsNotDeleted()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherTurns = await AddTurnsAsync(otherUserId, 1);

        await DeleteAsync(userId, [otherTurns[0].Id]);

        Assert.Single(await TurnIdsOfAsync(otherUserId));
    }

    // Finished turns, one minute apart, oldest first.
    private async Task<List<AssistantTurn>> AddTurnsAsync(Guid userId, int count)
    {
        await using var context = _database.CreateContext();
        var start = _database.Time.GetUtcNow();
        var turns = new List<AssistantTurn>();
        for (var i = 0; i < count; i++)
        {
            var turn = AssistantTurn.Start(userId, Guid.CreateVersion7(), $"Message {i}", start.AddMinutes(i));
            turn.Finish(AssistantTurnStatus.Completed);
            turns.Add(turn);
        }

        context.AssistantTurns.AddRange(turns);
        await context.SaveChangesAsync(Ct);
        return turns;
    }

    private async Task<List<Guid>> TurnIdsOfAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        return await context.AssistantTurns
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.CreatedAt)
            .Select(t => t.Id)
            .ToListAsync(Ct);
    }

    private async Task TrimAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        await AssistantConversation.TrimAsync(context, userId, Ct);
    }

    private async Task DeleteAsync(Guid userId, IEnumerable<Guid> turnIds)
    {
        await using var context = _database.CreateContext();
        await AssistantConversation.DeleteAsync(context, userId, turnIds, Ct);
    }
}
