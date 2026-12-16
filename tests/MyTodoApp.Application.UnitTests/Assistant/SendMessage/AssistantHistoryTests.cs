using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.SendMessage;

public sealed class AssistantHistoryTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private int _minutes;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task BuildAsync_NoEarlierTurns_IsEmpty()
    {
        var userId = await _database.AddUserAsync(Ct);
        var newTurn = await AddTurnAsync(userId, "Hi", null);

        Assert.Empty(await BuildAsync(userId, newTurn.Id));
    }

    [Fact]
    public async Task BuildAsync_CompletedTurn_IsTheUserMessageThenTheAnswer()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, "Hi", "Hello!");
        var newTurn = await AddTurnAsync(userId, "Add milk", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal([ChatRole.User, ChatRole.Assistant], history.Select(m => m.Role));
        Assert.Equal(["Hi", "Hello!"], history.Select(m => m.Text));
    }

    [Fact]
    public async Task BuildAsync_TwelveEarlierTurns_SendsTheNewestTenOldestFirst()
    {
        var userId = await _database.AddUserAsync(Ct);
        for (var i = 1; i <= 12; i++)
        {
            await AddTurnAsync(userId, $"Message {i}", $"Answer {i}");
        }

        var newTurn = await AddTurnAsync(userId, "Message 13", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal(20, history.Count);
        Assert.Equal("Message 3", history[0].Text);
        Assert.Equal("Answer 12", history[^1].Text);
    }

    [Fact]
    public async Task BuildAsync_TurnWithActions_AddsTheDoneLine()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, "Add milk and bread", "Added both.", actions: ["create_task", "create_task"]);
        var newTurn = await AddTurnAsync(userId, "Thanks", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal("Added both.\n[App: done: create_task, create_task]", history[1].Text);
    }

    [Fact]
    public async Task BuildAsync_TurnWithACountedAction_KeepsTheCountInTheDoneLine()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, "Make a Trip list with 10 things", "Done.", actions: ["create_list", "create_tasks:10"]);
        var newTurn = await AddTurnAsync(userId, "Thanks", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal("Done.\n[App: done: create_list, create_tasks:10]", history[1].Text);
    }

    [Fact]
    public async Task BuildAsync_FailedTurn_SaysItWasNotFinished()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, "Add milk", "I'll add", status: AssistantTurnStatus.Failed);
        var newTurn = await AddTurnAsync(userId, "Did it work?", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal("I'll add\n" + AssistantHistory.NotFinished, history[1].Text);
    }

    [Fact]
    public async Task BuildAsync_CompletedTurnWithNothingInIt_SaysNoAnswer()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(userId, "Hi", "");
        var newTurn = await AddTurnAsync(userId, "Hello?", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal(AssistantHistory.NoAnswer, history[1].Text);
    }

    [Fact]
    public async Task BuildAsync_AskedToDelete_SaysWhetherTheTaskIsStillThere()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var kept = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Kept");
        await AddTurnAsync(userId, "Delete kept", "Please confirm.", confirmTaskId: kept.Id);
        await AddTurnAsync(userId, "Delete gone", "Please confirm.", confirmTaskId: Guid.CreateVersion7());
        var newTurn = await AddTurnAsync(userId, "Next", null);

        var history = await BuildAsync(userId, newTurn.Id);

        Assert.Equal("Please confirm.\n" + AssistantHistory.ConfirmedNotDeleted, history[1].Text);
        Assert.Equal("Please confirm.\n" + AssistantHistory.ConfirmedDeleted, history[3].Text);
    }

    [Fact]
    public async Task BuildAsync_AnotherUsersTurns_AreNotIncluded()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        await AddTurnAsync(otherUserId, "Their secret", "Their answer");
        var newTurn = await AddTurnAsync(userId, "Hi", null);

        Assert.Empty(await BuildAsync(userId, newTurn.Id));
    }

    // A turn one minute after the previous one. "assistantText" null: still running (the new turn).
    private async Task<AssistantTurn> AddTurnAsync(
        Guid userId,
        string userText,
        string? assistantText,
        string[]? actions = null,
        Guid? confirmTaskId = null,
        AssistantTurnStatus status = AssistantTurnStatus.Completed)
    {
        var turn = AssistantTurn.Start(
            userId, Guid.CreateVersion7(), userText, _database.Time.GetUtcNow().AddMinutes(_minutes++));
        if (assistantText is not null)
        {
            turn.Record(assistantText, actions ?? [], confirmTaskId);
            turn.Finish(status);
        }

        await using var context = _database.CreateContext();
        context.AssistantTurns.Add(turn);
        await context.SaveChangesAsync(Ct);
        return turn;
    }

    private async Task<IReadOnlyList<ChatMessage>> BuildAsync(Guid userId, Guid newTurnId)
    {
        await using var context = _database.CreateContext();
        return await AssistantHistory.BuildAsync(context, userId, newTurnId, Ct);
    }
}
