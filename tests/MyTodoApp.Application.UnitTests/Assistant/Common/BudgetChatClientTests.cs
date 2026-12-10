using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class BudgetChatClientTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly AssistantCost Cost = AssistantCost.From(new AssistantOptions());
    private static readonly UsageDetails Usage = new() { InputTokenCount = 6_000, OutputTokenCount = 150 };

    private readonly RecordingBudget _budget = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stream_AnswerWithUsage_ReservesTheWorstCaseThenSettlesTheRealCost()
    {
        var model = new FakeChatClient(Answer("Hi", Usage));
        List<ChatMessage> messages = [new(ChatRole.User, "Hello")];
        var options = Options();

        var text = await StreamTextAsync(Create(model), messages, options);

        Assert.Equal("Hi", text);
        var reserved = Assert.Single(_budget.Reserved);
        Assert.Equal((UserId, Cost.WorstCase(messages, options)), reserved);
        Assert.Equal((reserved.NanoUsd, 675_000L), Assert.Single(_budget.Settled));
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task Stream_NoUsageReported_KeepsTheReservation()
    {
        var model = new FakeChatClient(Answer("Hi", usage: null));

        await StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options());

        Assert.Single(_budget.Reserved);
        Assert.Empty(_budget.Settled);
        Assert.Empty(_budget.Refunded);
    }

    [Fact]
    public async Task Stream_BusyBeforeAnyOutput_RefundsAndRethrows()
    {
        var model = new FailingModel(new AssistantBusyException(), updatesFirst: 0);

        await Assert.ThrowsAsync<AssistantBusyException>(
            () => StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options()));

        Assert.Single(_budget.Refunded);
        Assert.Empty(_budget.Settled);
    }

    [Fact]
    public async Task Stream_BusyAfterSomeOutput_KeepsTheReservation()
    {
        var model = new FailingModel(new AssistantBusyException(), updatesFirst: 1);

        await Assert.ThrowsAsync<AssistantBusyException>(
            () => StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options()));

        Assert.Empty(_budget.Refunded);
        Assert.Empty(_budget.Settled);
    }

    [Fact]
    public async Task Stream_OtherFailure_KeepsTheReservation()
    {
        var model = new FailingModel(new HttpRequestException("Connection reset."), updatesFirst: 0);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options()));

        Assert.Single(_budget.Reserved);
        Assert.Empty(_budget.Refunded);
        Assert.Empty(_budget.Settled);
    }

    [Fact]
    public async Task Stream_CancelledDuringTheCall_KeepsTheReservation()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var model = new FailingModel(new OperationCanceledException(cancellation.Token), updatesFirst: 1);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options()));

        Assert.Single(_budget.Reserved);
        Assert.Empty(_budget.Refunded);
        Assert.Empty(_budget.Settled);
    }

    [Fact]
    public async Task Stream_InputTooLarge_ReservesNothingAndDoesNotCallTheModel()
    {
        var model = new FakeChatClient(Answer("Hi", Usage));
        List<ChatMessage> messages = [new(ChatRole.User, new string('a', AssistantCost.MaxInputBytes))];

        await Assert.ThrowsAsync<AssistantInputTooLargeException>(
            () => StreamTextAsync(Create(model), messages, Options()));

        Assert.Empty(_budget.Reserved);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task Stream_LimitReached_DoesNotCallTheModel()
    {
        var model = new FakeChatClient(Answer("Hi", Usage));
        _budget.LimitReached = new AssistantLimitReachedException(AssistantLimit.User, new DateOnly(2026, 11, 1));

        await Assert.ThrowsAsync<AssistantLimitReachedException>(
            () => StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options()));

        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task Stream_UserId_IsNotSentToTheModel()
    {
        var model = new FakeChatClient(Answer("Hi", Usage));

        await StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], Options());

        var sentOptions = Assert.Single(model.Options);
        Assert.False(sentOptions?.AdditionalProperties?.ContainsKey(AssistantChatOptions.UserIdKey) ?? false);
    }

    [Fact]
    public async Task Stream_NoUserId_ThrowsBeforeReserving()
    {
        var model = new FakeChatClient(Answer("Hi", Usage));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => StreamTextAsync(Create(model), [new(ChatRole.User, "Hello")], new ChatOptions { MaxOutputTokens = 100 }));

        Assert.Empty(_budget.Reserved);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task GetResponseAsync_AnyCall_ThrowsSoNothingBypassesTheBudget()
    {
        using var client = Create(new FakeChatClient(Answer("Hi", Usage)));

        await Assert.ThrowsAsync<NotSupportedException>(
            () => client.GetResponseAsync([new(ChatRole.User, "Hello")], Options(), Ct));

        Assert.Empty(_budget.Reserved);
    }

    [Fact]
    public async Task UseAssistantBudget_UnderFunctionInvocation_ChargesEveryModelCallOfATurn()
    {
        var tool = AIFunctionFactory.Create(() => "ok", "get_lists");
        var model = new FakeChatClient(
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "get_lists"), new UsageContent(Usage)]),
            Answer("Done.", Usage));
        var services = new ServiceCollection()
            .AddSingleton<IAssistantBudget>(_budget)
            .AddSingleton(Microsoft.Extensions.Options.Options.Create(new AssistantOptions()))
            .BuildServiceProvider();
        using var pipeline = model.AsBuilder().UseFunctionInvocation().UseAssistantBudget().Build(services);
        var options = Options();
        options.Tools = [tool];

        var text = await StreamTextAsync(pipeline, [new(ChatRole.User, "What lists do I have?")], options);

        Assert.Equal("Done.", text);
        Assert.Equal(2, _budget.Reserved.Count);
        Assert.Equal(2, _budget.Settled.Count);
    }

    private BudgetChatClient Create(IChatClient model) => new(model, _budget, Cost);

    private static ChatOptions Options()
    {
        var options = new ChatOptions { MaxOutputTokens = 1_000 };
        AssistantChatOptions.SetUserId(options, UserId);
        return options;
    }

    private static ChatMessage Answer(string text, UsageDetails? usage) =>
        new(ChatRole.Assistant, usage is null ? [new TextContent(text)] : [new TextContent(text), new UsageContent(usage)]);

    private static async Task<string> StreamTextAsync(IChatClient client, List<ChatMessage> messages, ChatOptions options)
    {
        var text = string.Empty;
        await foreach (var update in client.GetStreamingResponseAsync(messages, options, Ct))
        {
            text += update.Text;
        }

        return text;
    }

    /// <summary>Records what the client asked; reserving can fail like a used-up limit.</summary>
    private sealed class RecordingBudget : IAssistantBudget
    {
        public List<(Guid UserId, long NanoUsd)> Reserved { get; } = [];

        public List<(long ReservedNanoUsd, long ActualNanoUsd)> Settled { get; } = [];

        public List<AssistantReservation> Refunded { get; } = [];

        public AssistantLimitReachedException? LimitReached { get; set; }

        public Task<AssistantReservation> ReserveAsync(Guid userId, long worstNanoUsd, CancellationToken ct)
        {
            if (LimitReached is not null)
            {
                throw LimitReached;
            }

            Reserved.Add((userId, worstNanoUsd));
            return Task.FromResult(new AssistantReservation(userId, new DateOnly(2026, 11, 1), worstNanoUsd));
        }

        public Task SettleAsync(AssistantReservation reservation, long actualNanoUsd, CancellationToken ct)
        {
            Settled.Add((reservation.NanoUsd, actualNanoUsd));
            return Task.CompletedTask;
        }

        public Task RefundAsync(AssistantReservation reservation, CancellationToken ct)
        {
            Refunded.Add(reservation);
            return Task.CompletedTask;
        }
    }

    /// <summary>A model that sends some text, then fails.</summary>
    private sealed class FailingModel(Exception failure, int updatesFirst) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            for (var i = 0; i < updatesFirst; i++)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Partial ");
            }

            throw failure;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
