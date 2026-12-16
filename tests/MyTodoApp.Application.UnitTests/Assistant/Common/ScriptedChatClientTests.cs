using System.Text.Json;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class ScriptedChatClientTests
{
    private readonly ScriptedChatClient _model = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stream_AnyMessage_AnswersInPartsThenReportsUsage()
    {
        var updates = await StreamAsync([new(ChatRole.User, "Hello")], Ct);

        Assert.Equal(2, updates.Count(u => u.Text.Length > 0));
        Assert.Equal(ScriptedChatClient.Answer, string.Concat(updates.Select(u => u.Text)));
        var usage = Assert.IsType<UsageContent>(Assert.Single(updates[^1].Contents));
        Assert.Equal(10, usage.Details.InputTokenCount);
        Assert.Equal(5, usage.Details.OutputTokenCount);
    }

    [Fact]
    public async Task Stream_Busy_ThrowsBusyBeforeAnyOutput()
    {
        await Assert.ThrowsAsync<AssistantBusyException>(() => StreamAsync([new(ChatRole.User, "Please [busy]")], Ct));
    }

    [Fact]
    public async Task Stream_Slow_WaitsUntilCancelled()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var stream = StreamAsync([new(ChatRole.User, "[slow]")], cancellation.Token);
        Assert.False(stream.IsCompleted);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream);
    }

    [Fact]
    public async Task Stream_Pause_SendsTheFirstPartThenWaitsUntilCancelled()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var stream = _model
            .GetStreamingResponseAsync([new(ChatRole.User, "Say hi [pause]")], cancellationToken: cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        Assert.True(await stream.MoveNextAsync());
        Assert.Equal(ScriptedChatClient.Answer[..(ScriptedChatClient.Answer.Length / 2)], stream.Current.Text);

        var next = stream.MoveNextAsync().AsTask();
        Assert.False(next.IsCompleted);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public async Task Stream_Add_AsksForCreateTaskWithTheTitle()
    {
        var call = await SingleToolCallAsync([new(ChatRole.User, "add Buy milk")]);

        Assert.Equal("create_task", call.Name);
        Assert.Equal("Buy milk", call.Arguments!["title"]);
        Assert.False(call.Arguments.ContainsKey("dueDate"));
    }

    [Fact]
    public async Task Stream_AddToday_UsesTodayFromTheSystemPrompt()
    {
        var call = await SingleToolCallAsync(
        [
            new(ChatRole.System, "Be brief. Today is Friday, 2026-11-27 (time zone Europe/Paris)."),
            new(ChatRole.User, "add Buy milk today"),
        ]);

        Assert.Equal("Buy milk", call.Arguments!["title"]);
        Assert.Equal("2026-11-27", call.Arguments["dueDate"]);
    }

    [Fact]
    public async Task Stream_Delete_AsksForDeleteTaskWithTheIdAndReportsUsage()
    {
        var taskId = Guid.NewGuid().ToString();

        var updates = await StreamAsync([new(ChatRole.User, $"  delete {taskId}  ")], Ct);

        var update = Assert.Single(updates);
        Assert.Equal(string.Empty, update.Text);
        var call = Assert.IsType<FunctionCallContent>(update.Contents[0]);
        Assert.Equal("delete_task", call.Name);
        Assert.False(string.IsNullOrEmpty(call.CallId));
        Assert.Equal(new Dictionary<string, object?> { ["taskId"] = taskId }, call.Arguments);
        var usage = Assert.IsType<UsageContent>(update.Contents[1]);
        Assert.Equal(10, usage.Details.InputTokenCount);
        Assert.Equal(5, usage.Details.OutputTokenCount);
    }

    [Fact]
    public async Task Stream_DeleteWithANonId_PassesTheTextOnForTheToolToReject()
    {
        var call = await SingleToolCallAsync([new(ChatRole.User, "DELETE not-an-id")]);

        Assert.Equal("delete_task", call.Name);
        Assert.Equal("not-an-id", call.Arguments!["taskId"]);
    }

    [Fact]
    public async Task Stream_DeleteWithoutAnId_IsAnOrdinaryAnswer()
    {
        var updates = await StreamAsync([new(ChatRole.User, "delete ")], Ct);

        Assert.Empty(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>());
        Assert.Equal(ScriptedChatClient.Answer, string.Concat(updates.Select(u => u.Text)));
    }

    [Fact]
    public async Task Stream_AddTasks_AsksForCreateTasksWithTheTitles()
    {
        var call = await SingleToolCallAsync([new(ChatRole.User, "add tasks Bread, Milk ,Eggs")]);

        Assert.Equal("create_tasks", call.Name);
        Assert.Equal(new Dictionary<string, object?> { ["titles"] = new[] { "Bread", "Milk", "Eggs" } }, call.Arguments);
    }

    [Fact]
    public async Task Stream_MakeList_AsksForCreateListWithTheName()
    {
        var call = await SingleToolCallAsync([new(ChatRole.User, "make list Trip")]);

        Assert.Equal("create_list", call.Name);
        Assert.Equal(new Dictionary<string, object?> { ["name"] = "Trip" }, call.Arguments);
    }

    [Fact]
    public async Task Stream_MakeListWith_AsksForTheListFirst()
    {
        var call = await SingleToolCallAsync([new(ChatRole.User, "make list Trip with Passport, Tickets")]);

        Assert.Equal("create_list", call.Name);
        Assert.Equal(new Dictionary<string, object?> { ["name"] = "Trip" }, call.Arguments);
    }

    [Fact]
    public async Task Stream_MakeListWithAfterTheListWasCreated_AsksForCreateTasksInIt()
    {
        var listId = Guid.NewGuid();
        var result = JsonSerializer.SerializeToElement(new CreatedListResult(listId, "Trip"), JsonSerializerOptions.Web);

        var call = await SingleToolCallAsync(
        [
            new(ChatRole.User, "make list Trip with Passport, Tickets"),
            new(ChatRole.Assistant, [new FunctionCallContent("call-1", "create_list")]),
            new(ChatRole.Tool, [new FunctionResultContent("call-1", result)]),
        ]);

        Assert.Equal("create_tasks", call.Name);
        Assert.Equal(new[] { "Passport", "Tickets" }, call.Arguments!["titles"]);
        Assert.Equal(listId.ToString(), call.Arguments["listId"]);
    }

    [Fact]
    public async Task Stream_MakeListWithButTheListFailed_SaysDone()
    {
        var result = JsonSerializer.SerializeToElement(new ToolError("A list with this name already exists."), JsonSerializerOptions.Web);

        var updates = await StreamAsync(
        [
            new(ChatRole.User, "make list Trip with Passport"),
            new(ChatRole.Assistant, [new FunctionCallContent("call-1", "create_list")]),
            new(ChatRole.Tool, [new FunctionResultContent("call-1", result)]),
        ],
            Ct);

        Assert.Equal(ScriptedChatClient.Done, string.Concat(updates.Select(u => u.Text)));
    }

    [Fact]
    public async Task Stream_MakeListWithAfterTheTasks_SaysDone()
    {
        var listId = Guid.NewGuid();
        var list = JsonSerializer.SerializeToElement(new CreatedListResult(listId, "Trip"), JsonSerializerOptions.Web);
        var tasks = JsonSerializer.SerializeToElement(new { tasks = Array.Empty<object>() });

        var updates = await StreamAsync(
        [
            new(ChatRole.User, "make list Trip with Passport"),
            new(ChatRole.Assistant, [new FunctionCallContent("call-1", "create_list")]),
            new(ChatRole.Tool, [new FunctionResultContent("call-1", list)]),
            new(ChatRole.Assistant, [new FunctionCallContent("call-2", "create_tasks")]),
            new(ChatRole.Tool, [new FunctionResultContent("call-2", tasks)]),
        ],
            Ct);

        Assert.Equal(ScriptedChatClient.Done, string.Concat(updates.Select(u => u.Text)));
    }

    [Fact]
    public async Task Stream_AfterADeleteToolResult_SaysDone()
    {
        var result = JsonSerializer.SerializeToElement(new { confirmationShown = true, deleted = false });

        var updates = await StreamAsync(
        [
            new(ChatRole.User, $"delete {Guid.NewGuid()}"),
            new(ChatRole.Assistant, [new FunctionCallContent("call-1", "delete_task")]),
            new(ChatRole.Tool, [new FunctionResultContent("call-1", result)]),
        ],
            Ct);

        Assert.Equal(ScriptedChatClient.Done, string.Concat(updates.Select(u => u.Text)));
        Assert.Empty(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>());
    }

    [Fact]
    public async Task Stream_AfterAToolResult_SaysDone()
    {
        var updates = await StreamAsync(
        [
            new(ChatRole.User, "add Buy milk"),
            new(ChatRole.Assistant, [new FunctionCallContent("call-1", "create_task")]),
            new(ChatRole.Tool, [new FunctionResultContent("call-1", JsonSerializer.SerializeToElement(new { ok = true }))]),
        ],
            Ct);

        Assert.Equal(ScriptedChatClient.Done, string.Concat(updates.Select(u => u.Text)));
    }

    [Fact]
    public async Task GetResponseAsync_AnyMessage_IsTheWholeStreamedAnswer()
    {
        var response = await _model.GetResponseAsync([new(ChatRole.User, "Hello")], cancellationToken: Ct);

        Assert.Equal(ScriptedChatClient.Answer, response.Text);
    }

    [Fact]
    public void GetService_ItsOwnType_ReturnsItselfButNotWithAKey()
    {
        Assert.Same(_model, _model.GetService(typeof(ScriptedChatClient)));
        Assert.Same(_model, _model.GetService(typeof(IChatClient)));
        Assert.Null(_model.GetService(typeof(ScriptedChatClient), "some-key"));
        Assert.Null(_model.GetService(typeof(string)));
    }

    private async Task<FunctionCallContent> SingleToolCallAsync(List<ChatMessage> messages)
    {
        var updates = await StreamAsync(messages, Ct);
        return Assert.Single(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>());
    }

    private async Task<List<ChatResponseUpdate>> StreamAsync(List<ChatMessage> messages, CancellationToken ct)
    {
        List<ChatResponseUpdate> updates = [];
        await foreach (var update in _model.GetStreamingResponseAsync(messages, cancellationToken: ct))
        {
            updates.Add(update);
        }

        return updates;
    }
}
