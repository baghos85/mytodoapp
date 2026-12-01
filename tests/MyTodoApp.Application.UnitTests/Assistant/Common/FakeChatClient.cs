using Microsoft.Extensions.AI;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

/// <summary>A pretend model: returns the prepared answers in order and remembers what it was sent.</summary>
internal sealed class FakeChatClient(params ChatMessage[] answers) : IChatClient
{
    private readonly Queue<ChatMessage> _answers = new(answers);

    public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(messages.ToList());
        return Task.FromResult(new ChatResponse(_answers.Dequeue()));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming comes in a later step.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
