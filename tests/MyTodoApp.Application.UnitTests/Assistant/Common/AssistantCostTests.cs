using System.Text;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantCostTests
{
    // The defaults: $0.10 and $0.50 per million tokens = 100 and 500 nano-dollars per token.
    private static readonly AssistantCost Cost = AssistantCost.From(new AssistantOptions());

    [Fact]
    public void WorstCase_SmallCall_IsInputBytesPlusOverheadAtInputPriceAndAllOutputAtOutputPrice()
    {
        List<ChatMessage> messages = [new(ChatRole.System, "Be brief."), new(ChatRole.User, "Add milk")];
        var options = new ChatOptions { MaxOutputTokens = 1_000 };

        var worst = Cost.WorstCase(messages, options);

        var inputBytes = AssistantCost.InputBytes(messages, options);
        Assert.Equal(((inputBytes + AssistantCost.HiddenOverheadBytes) * 100L) + (1_000L * 500), worst);
    }

    [Fact]
    public void InputBytes_Text_CountsAtLeastItsUtf8Bytes()
    {
        var text = string.Concat(Enumerable.Repeat("café 🙂 ", 100));
        List<ChatMessage> empty = [new(ChatRole.User, "")];
        List<ChatMessage> withText = [new(ChatRole.User, text)];

        var added = AssistantCost.InputBytes(withText, null) - AssistantCost.InputBytes(empty, null);

        Assert.True(added >= Encoding.UTF8.GetByteCount(text), $"Only {added} bytes counted.");
    }

    [Fact]
    public void InputBytes_Tools_AreCountedWithTheirSchema()
    {
        List<ChatMessage> messages = [new(ChatRole.User, "Hi")];
        var tool = AIFunctionFactory.Create((string title, int priority) => title, "create_task", "Adds a task.");

        var withTool = AssistantCost.InputBytes(messages, new ChatOptions { Tools = [tool] });

        var schemaBytes = Encoding.UTF8.GetByteCount(tool.JsonSchema.GetRawText());
        Assert.True(
            withTool >= AssistantCost.InputBytes(messages, null) + "create_task".Length + "Adds a task.".Length + schemaBytes);
    }

    [Fact]
    public void InputBytes_Instructions_AreCounted()
    {
        List<ChatMessage> messages = [new(ChatRole.User, "Hi")];
        const string Instructions = "Answer in one short sentence.";

        var withInstructions = AssistantCost.InputBytes(messages, new ChatOptions { Instructions = Instructions });

        Assert.Equal(AssistantCost.InputBytes(messages, null) + Encoding.UTF8.GetByteCount(Instructions), withInstructions);
    }

    [Fact]
    public void WorstCase_MoreThanTheCap_ThrowsInputTooLarge()
    {
        List<ChatMessage> messages = [new(ChatRole.User, new string('a', AssistantCost.MaxInputBytes))];

        Assert.Throws<AssistantInputTooLargeException>(
            () => Cost.WorstCase(messages, new ChatOptions { MaxOutputTokens = 1_000 }));
    }

    [Fact]
    public void WorstCase_NoMaxOutputTokens_Throws()
    {
        List<ChatMessage> messages = [new(ChatRole.User, "Hi")];

        Assert.Throws<InvalidOperationException>(() => Cost.WorstCase(messages, new ChatOptions()));
    }

    [Fact]
    public void Actual_ReportedTokens_ArePriced()
    {
        var actual = Cost.Actual(new UsageDetails { InputTokenCount = 6_000, OutputTokenCount = 150 });

        Assert.Equal(675_000, actual);
    }

    [Fact]
    public void Actual_LessThanOneNanoDollar_RoundsUp()
    {
        var cheap = new AssistantCost(0.000001m, 0.000001m);

        Assert.Equal(1, cheap.Actual(new UsageDetails { InputTokenCount = 1 }));
    }

    [Fact]
    public void Actual_NoCounts_IsZero()
    {
        Assert.Equal(0, Cost.Actual(new UsageDetails()));
    }
}
