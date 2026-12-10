using System.Net;
using MyTodoApp.Api.IntegrationTests.Assistant.Common;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Api.IntegrationTests.Assistant.GetConversation;

/// <summary>
/// Endpoint 23, <c>GET /api/v1/assistant/conversation</c> (SPEC 11.4). The factory allows nobody to use the assistant,
/// so these tests also show that reading the chat needs only sign-in.
/// </summary>
public sealed class GetConversationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private DateTimeOffset Now => factory.Time.GetUtcNow();

    [Fact]
    public async Task GetConversation_NoTurns_Returns200WithEmptyTurns()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        Assert.Empty(await client.Http.GetTurnsOkAsync());
    }

    [Fact]
    public async Task GetConversation_StoredTurns_ReturnsThemOldestFirstInTheContractShape()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Groceries");
        var task = await client.Http.CreateTaskOkAsync(list.Id, "Buy milk", dueDate: "2026-12-04");
        var older = await AssistantApi.AddTurnAsync(
            factory, user.Id, Now, minutesAgo: 10, userText: "Add bread", assistantText: "Added.",
            actionsDone: ["create_task", "create_task"]);
        var newer = await AssistantApi.AddTurnAsync(
            factory, user.Id, Now, minutesAgo: 5, userText: "Delete buy milk", assistantText: "Please confirm.",
            confirmTaskId: task.Id);

        var turns = await client.Http.GetTurnsOkAsync();

        Assert.Equal(2, turns.Length);
        Assert.Equal(
            ["id", "clientMessageId", "userText", "assistantText", "actionsDone", "status", "confirmation", "createdAt"],
            turns[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(older.Id, turns[0].GetProperty("id").GetGuid());
        Assert.Equal(older.ClientMessageId, turns[0].GetProperty("clientMessageId").GetGuid());
        Assert.Equal("Add bread", turns[0].GetProperty("userText").GetString());
        Assert.Equal("Added.", turns[0].GetProperty("assistantText").GetString());
        Assert.Equal(
            ["create_task", "create_task"],
            turns[0].GetProperty("actionsDone").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("completed", turns[0].GetProperty("status").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, turns[0].GetProperty("confirmation").ValueKind);
        Assert.Equal("2026-11-27T09:20:00Z", turns[0].GetProperty("createdAt").GetString());

        Assert.Equal(newer.Id, turns[1].GetProperty("id").GetGuid());
        Assert.Empty(turns[1].GetProperty("actionsDone").EnumerateArray());
        var confirmation = turns[1].GetProperty("confirmation");
        Assert.Equal(["action", "taskId", "summary"], confirmation.EnumerateObject().Select(p => p.Name));
        Assert.Equal("deleteTask", confirmation.GetProperty("action").GetString());
        Assert.Equal(task.Id, confirmation.GetProperty("taskId").GetGuid());
        Assert.Equal("Delete \"Buy milk\" (Groceries, due 2026-12-04)?", confirmation.GetProperty("summary").GetString());
    }

    [Fact]
    public async Task GetConversation_EveryStatus_IsACamelCaseStringAndAStuckRunningTurnIsInterrupted()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Running, minutesAgo: 30);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Failed, minutesAgo: 20);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Interrupted, minutesAgo: 10);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Completed, minutesAgo: 5);

        var turns = await client.Http.GetTurnsOkAsync();

        Assert.Equal(
            ["interrupted", "failed", "interrupted", "completed"],
            turns.Select(t => t.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task GetConversation_TurnRunning_IsRunning()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Running, minutesAgo: 1);

        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());

        Assert.Equal("running", turn.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetConversation_CardForAnotherUsersTask_IsNull()
    {
        using var owner = factory.CreateCookieClient();
        using var client = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        var user = await client.RegisterAndLoginAsync(factory);
        var secret = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, confirmTaskId: secret.Id);

        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());

        Assert.Equal(System.Text.Json.JsonValueKind.Null, turn.GetProperty("confirmation").ValueKind);
    }

    [Fact]
    public async Task GetConversation_AnotherUserHasTurns_NeverReturnsThem()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        var ownerUser = await owner.RegisterAndLoginAsync(factory);
        var otherUser = await other.RegisterAndLoginAsync(factory);
        await AssistantApi.AddTurnAsync(factory, ownerUser.Id, Now, userText: "Secret");
        var otherTurn = await AssistantApi.AddTurnAsync(factory, otherUser.Id, Now);

        var turns = await other.Http.GetTurnsOkAsync();

        Assert.Equal([otherTurn.Id], turns.Select(t => t.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task GetConversation_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetConversationAsync();

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
