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
