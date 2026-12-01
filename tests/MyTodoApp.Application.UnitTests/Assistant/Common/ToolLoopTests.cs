using System.ComponentModel;
using Microsoft.Extensions.AI;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class ToolLoopTests
{
    [Fact]
    public async Task ToolLoop_ModelAsksForTool_RunsItAndSendsResultBack()
    {
        // Arrange: the tool, an ordinary C# method.
        var created = new List<string>();

        [Description("Creates a task.")]
        string CreateTask(string title)
        {
            created.Add(title);
            return $"Created '{title}'";
        }

        // Arrange: what the model will answer, in order (a tool request, then text).
        var call = new FunctionCallContent(
            "call-1",
            "create_task",
            new Dictionary<string, object?> { ["title"] = "buy milk" });

        var model = new FakeChatClient(
            new ChatMessage(ChatRole.Assistant, [call]),
            new ChatMessage(ChatRole.Assistant, "Done!"));

        // Arrange: wrap the model with the tool loop and offer it the tool.
        using var chat = model.AsBuilder().UseFunctionInvocation().Build();
        var options = new ChatOptions { Tools = [AIFunctionFactory.Create(CreateTask, "create_task")] };

        // Act: send the user's message.
        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "add buy milk")],
            options,
            TestContext.Current.CancellationToken);

        // Assert: the tool ran once, the user got the answer, the model was asked twice.
        Assert.Equal(["buy milk"], created);
        Assert.Equal("Done!", response.Text);
        Assert.Equal(2, model.Requests.Count);

        // Assert: the second request contains the tool's result, linked by its id.
        var result = Assert.Single(
            model.Requests[1].SelectMany(m => m.Contents).OfType<FunctionResultContent>());
        Assert.Equal("call-1", result.CallId);
        Assert.Equal("Created 'buy milk'", result.Result?.ToString());
    }
}
