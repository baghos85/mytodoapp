using MyTodoApp.Application.Assistant.GetConversation;
using MyTodoApp.Application.UnitTests.Assistant.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.GetConversation;

public sealed class GetConversationHandlerTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_NoTurns_ReturnsEmptyTurns()
    {
        var userId = await _database.AddUserAsync(Ct);

        var conversation = await HandleAsync(userId);

        Assert.Empty(conversation.Turns);
    }

    [Fact]
    public async Task HandleAsync_SeveralTurns_ReturnsThemOldestFirstWithEveryField()
    {
        var userId = await _database.AddUserAsync(Ct);
        var newer = await _database.AddTurnAsync(userId, Ct, minutesAgo: 5, userText: "Second", assistantText: "Two");
        var older = await _database.AddTurnAsync(
            userId, Ct, AssistantTurnStatus.Failed, minutesAgo: 10, userText: "First", assistantText: "One");

        var conversation = await HandleAsync(userId);

        Assert.Equal([older.Id, newer.Id], conversation.Turns.Select(t => t.Id));
        var first = conversation.Turns[0];
        Assert.Equal(older.ClientMessageId, first.ClientMessageId);
        Assert.Equal("First", first.UserText);
        Assert.Equal("One", first.AssistantText);
        Assert.Empty(first.ActionsDone);
        Assert.Equal(AssistantTurnStatus.Failed, first.Status);
        Assert.Null(first.Confirmation);
        Assert.Equal(_database.Time.GetUtcNow().AddMinutes(-10).UtcDateTime, first.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, first.CreatedAt.Kind);
        Assert.Equal(AssistantTurnStatus.Completed, conversation.Turns[1].Status);
    }

    [Fact]
    public async Task HandleAsync_TurnsWithTheSameCreatedAt_AreOrderedById()
    {
        var userId = await _database.AddUserAsync(Ct);
        var a = await _database.AddTurnAsync(userId, Ct, minutesAgo: 1);
        var b = await _database.AddTurnAsync(userId, Ct, minutesAgo: 1);

        var conversation = await HandleAsync(userId);

        // Two v7 ids made in the same millisecond may come in either order, so the expected order is computed.
        var byId = new[] { a.Id, b.Id }.OrderBy(id => id.ToString(), StringComparer.Ordinal);
        Assert.Equal(byId, conversation.Turns.Select(t => t.Id));
    }

    [Fact]
    public async Task HandleAsync_MoreThan25Turns_ReturnsTheNewest25OldestFirst()
    {
        var userId = await _database.AddUserAsync(Ct);
        var turns = new List<AssistantTurn>();
        for (var i = 27; i > 0; i--)
        {
            turns.Add(await _database.AddTurnAsync(userId, Ct, minutesAgo: i));
        }

        var conversation = await HandleAsync(userId);

        Assert.Equal(turns.Skip(2).Select(t => t.Id), conversation.Turns.Select(t => t.Id));
    }

    [Fact]
    public async Task HandleAsync_RunningTurnUnderTwoMinutesOld_IsRunning()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Running, minutesAgo: 1.99);

        var conversation = await HandleAsync(userId);

        Assert.Equal(AssistantTurnStatus.Running, Assert.Single(conversation.Turns).Status);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(30)]
    public async Task HandleAsync_RunningTurnTwoMinutesOrOlder_IsInterrupted(double minutesAgo)
    {
        var userId = await _database.AddUserAsync(Ct);
        var turn = await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Running, minutesAgo: minutesAgo);

        var conversation = await HandleAsync(userId);

        Assert.Equal(AssistantTurnStatus.Interrupted, Assert.Single(conversation.Turns).Status);
        Assert.Equal(AssistantTurnStatus.Running, (await StoredTurnAsync(turn.Id)).Status);
    }

    [Fact]
    public async Task HandleAsync_InterruptedTurn_StaysInterrupted()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, AssistantTurnStatus.Interrupted);

        var conversation = await HandleAsync(userId);

        Assert.Equal(AssistantTurnStatus.Interrupted, Assert.Single(conversation.Turns).Status);
    }

    [Fact]
    public async Task HandleAsync_ActionsDone_AreSplitIntoToolNames()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, actionsDone: ["create_task", "complete_task", "create_tasks:10"]);

        var conversation = await HandleAsync(userId);

        Assert.Equal(["create_task", "complete_task", "create_tasks:10"], Assert.Single(conversation.Turns).ActionsDone);
    }

    [Fact]
    public async Task HandleAsync_LastTurnAsksToDeleteAnExistingTask_ReturnsTheCardWithTheServerSummary()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);
        var task = await _database.AddTaskAsync(userId, list.Id, Ct, title: "Buy milk", dueDate: new DateOnly(2026, 12, 4));
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 5);
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 1, assistantText: "Please confirm.", confirmTaskId: task.Id);

        var conversation = await HandleAsync(userId);

        Assert.Null(conversation.Turns[0].Confirmation);
        Assert.Equal(
            new ConfirmationDto("deleteTask", task.Id, "Delete \"Buy milk\" (Groceries, due 2026-12-04)?"),
            conversation.Turns[1].Confirmation);
    }

    [Fact]
    public async Task HandleAsync_EarlierTurnAskedToDeleteATask_HasNoCard()
    {
        var userId = await _database.AddUserAsync(Ct);
        var task = await _database.AddTaskAsync(userId, (await _database.GetInboxAsync(userId, Ct)).Id, Ct);
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 5, confirmTaskId: task.Id);
        await _database.AddTurnAsync(userId, Ct, minutesAgo: 1);

        var conversation = await HandleAsync(userId);

        Assert.All(conversation.Turns, t => Assert.Null(t.Confirmation));
    }

    [Fact]
    public async Task HandleAsync_CardTaskNoLongerExists_HasNoCard()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddTurnAsync(userId, Ct, confirmTaskId: Guid.CreateVersion7());

        var conversation = await HandleAsync(userId);

        Assert.Null(Assert.Single(conversation.Turns).Confirmation);
    }

    [Fact]
    public async Task HandleAsync_CardTaskBelongsToAnotherUser_HasNoCard()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var otherTask = await _database.AddTaskAsync(otherId, (await _database.GetInboxAsync(otherId, Ct)).Id, Ct);
        await _database.AddTurnAsync(userId, Ct, confirmTaskId: otherTask.Id);

        var conversation = await HandleAsync(userId);

        Assert.Null(Assert.Single(conversation.Turns).Confirmation);
    }

    [Fact]
    public async Task HandleAsync_AnotherUserHasTurns_ReturnsOnlyMine()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        var mine = await _database.AddTurnAsync(userId, Ct, minutesAgo: 5);
        await _database.AddTurnAsync(otherId, Ct, minutesAgo: 1, userText: "Secret");

        var conversation = await HandleAsync(userId);

        Assert.Equal([mine.Id], conversation.Turns.Select(t => t.Id));
    }

    private async Task<ConversationDto> HandleAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetConversationHandler(context, new FakeCurrentUser(userId), _database.Time);
        return await handler.HandleAsync(new GetConversationQuery(), Ct);
    }

    private async Task<AssistantTurn> StoredTurnAsync(Guid turnId)
    {
        await using var context = _database.CreateContext();
        return context.AssistantTurns.Single(t => t.Id == turnId);
    }
}
