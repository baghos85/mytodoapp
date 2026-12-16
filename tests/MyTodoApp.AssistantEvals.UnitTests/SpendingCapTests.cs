using Microsoft.Extensions.AI;

namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class SpendingCapTests
{
    // $1 per million input tokens and $10 per million output tokens: easy to count.
    private static readonly ModelPrices Prices = new(1m, 10m);

    private static readonly ChatOptions Options = new() { MaxOutputTokens = 1_000 };

    [Fact]
    public void WorstCaseUsd_CountsBytesPlusOverheadAndFullOutput()
    {
        List<ChatMessage> messages = [new(ChatRole.User, "Hello")];
        var bytes = SpendingCap.InputBytes(messages, Options);

        var worst = SpendingCap.WorstCaseUsd(messages, Options, Prices);

        Assert.Equal(((bytes + SpendingCap.HiddenOverheadBytes) * 1m + (1_000 * 10m)) / 1_000_000m, worst);
    }

    [Fact]
    public void WorstCaseUsd_WithoutMaxOutputTokens_Throws()
    {
        Assert.Throws<InvalidOperationException>(
            () => SpendingCap.WorstCaseUsd([new(ChatRole.User, "Hi")], new ChatOptions(), Prices));
    }

    [Fact]
    public void Reserve_OverTheCap_ThrowsAndCountsNothing()
    {
        var cap = new SpendingCap(0.05m);
        cap.Reserve(0.04m);

        Assert.Throws<SpendingCapReachedException>(() => cap.Reserve(0.02m));
        Assert.Equal(0.04m, cap.SpentUsd);
    }

    [Fact]
    public void Settle_ReplacesWorstCaseWithActual()
    {
        var cap = new SpendingCap(1m);
        var reserved = cap.Reserve(0.04m);

        cap.Settle(reserved, 0.01m);

        Assert.Equal(0.01m, cap.SpentUsd);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_CapNotAboveZero_Throws(int cap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpendingCap(cap));
    }

    [Fact]
    public async Task Client_CallWithinCap_SettlesToReportedTokens()
    {
        var cap = new SpendingCap(1m);
        var usage = new ModelUsage();
        using var client = new SpendingCapChatClient(
            new ScriptedModel(ScriptedModel.Text("Hi", input: 2_000, output: 100)), cap, Prices, usage);

        await DrainAsync(client);

        var expected = ((2_000 * 1m) + (100 * 10m)) / 1_000_000m;
        Assert.Equal(expected, cap.SpentUsd);
        Assert.Equal(expected, usage.CostUsd);
        Assert.Equal((1, 2_000L, 100L, 0), (usage.Calls, usage.InputTokens, usage.OutputTokens, usage.CallsWithoutUsage));
    }

    [Fact]
    public async Task Client_CallThatCouldPassTheCap_IsNotMade()
    {
        var model = new ScriptedModel(ScriptedModel.Text("Hi"));
        var cap = new SpendingCap(0.001m);
        using var client = new SpendingCapChatClient(model, cap, Prices, new ModelUsage());

        await Assert.ThrowsAsync<SpendingCapReachedException>(() => DrainAsync(client));

        Assert.Empty(model.Requests);
        Assert.Equal(0m, cap.SpentUsd);
    }

    [Fact]
    public async Task Client_NoUsageReported_KeepsTheWorstCase()
    {
        var cap = new SpendingCap(1m);
        var usage = new ModelUsage();
        using var client = new SpendingCapChatClient(
            new ScriptedModel(ScriptedModel.Text("Hi").WithoutUsage()), cap, Prices, usage);

        await DrainAsync(client);

        var worst = SpendingCap.WorstCaseUsd([new(ChatRole.User, "Hello")], Options, Prices);
        Assert.Equal(worst, cap.SpentUsd);
        Assert.Equal(worst, usage.CostUsd);
        Assert.Equal(1, usage.CallsWithoutUsage);
    }

    [Fact]
    public async Task Client_CallFails_KeepsTheWorstCase()
    {
        var cap = new SpendingCap(1m);
        var usage = new ModelUsage();
        using var client = new SpendingCapChatClient(
            new ScriptedModel(ScriptedModel.Answer.Failing(new HttpRequestException("down"))), cap, Prices, usage);

        await Assert.ThrowsAsync<HttpRequestException>(() => DrainAsync(client));

        var worst = SpendingCap.WorstCaseUsd([new(ChatRole.User, "Hello")], Options, Prices);
        Assert.Equal(worst, cap.SpentUsd);
        Assert.Equal((worst, 1), (usage.CostUsd, usage.CallsWithoutUsage));
    }

    [Fact]
    public async Task Client_NonStreamingCall_Throws()
    {
        using var client = new SpendingCapChatClient(
            new ScriptedModel(), new SpendingCap(1m), Prices, new ModelUsage());

        await Assert.ThrowsAsync<NotSupportedException>(
            () => client.GetResponseAsync([new(ChatRole.User, "Hello")], Options, TestContext.Current.CancellationToken));
    }

    private static async Task DrainAsync(IChatClient client)
    {
        await foreach (var _ in client.GetStreamingResponseAsync(
            [new(ChatRole.User, "Hello")], Options, TestContext.Current.CancellationToken))
        {
        }
    }
}
