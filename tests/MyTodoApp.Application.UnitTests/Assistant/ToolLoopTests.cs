using System.ComponentModel;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.UnitTests.Assistant.Common;

namespace MyTodoApp.Application.UnitTests.Assistant;

public sealed class ToolLoopTests
{
    [Fact]
    public async Task ToolLoop_ModelAsksForTool_RunsItAndSendsResultBack()
    {
        // Arrange 1: the tool. An ordinary C# method.
        var created = new List<string>();

        [Description("Creates a task.")]
        string CreateTask(string title)
        {
            created.Add(title);
            return $"Created '{title}'";
        }

        // Arrange 2: what the model will answer, in order.
        var call = new FunctionCallContent(
            "call-1",
            "create_task",   // (1) the name of the tool the model wants
            new Dictionary<string, object?> { ["title"] = "buy milk" });   // (2) the title it chose

        var model = new FakeChatClient(
            new ChatMessage(ChatRole.Assistant, [call]),    // first answer: "run this tool, please"
            new ChatMessage(ChatRole.Assistant, "Done!"));  // second answer: plain text

        // Arrange 3: wrap the model with the loop, and offer it the tool.
        using var chat = model.AsBuilder().UseFunctionInvocation().Build();   // (3) add the tool loop
        var options = new ChatOptions { Tools = [AIFunctionFactory.Create(CreateTask, "create_task")] };

        // Act: the user's message.
        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "add buy milk")],
            options,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["buy milk"], created);              // (4) your method ran once, with this title
        Assert.Equal("Done!", response.Text);      // the final answer reached the user
        Assert.Equal(2, model.Requests.Count);   // (5) how many times was the model asked?

        // The second request contains your tool's result, linked to the request by its id.
        var result = Assert.Single(
            model.Requests[1].SelectMany(m => m.Contents).OfType<FunctionResultContent>());
        Assert.Equal("call-1", result.CallId);
    }
}
