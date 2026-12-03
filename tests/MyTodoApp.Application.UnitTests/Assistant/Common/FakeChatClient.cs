using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

/// <summary>A pretend model: returns the prepared answers in order and remembers what it was sent.</summary>
internal sealed class FakeChatClient(params ChatMessage[] answers) : IChatClient
{
    private readonly Queue<ChatMessage> _answers = new(answers);

    public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

    /// <summary>The options of each streamed request (tools, limits).</summary>
    public List<ChatOptions?> Options { get; } = [];

    /// <summary>Thrown when the prepared answers run out, like a broken connection.</summary>
    public Exception? FailWhenDone { get; init; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(messages.ToList());
        return Task.FromResult(new ChatResponse(_answers.Dequeue()));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(messages.ToList());
        Options.Add(options);
        if (!_answers.TryDequeue(out var answer))
        {
            throw FailWhenDone ?? new InvalidOperationException("The fake model has no more answers.");
        }

        await Task.Yield();
        foreach (var update in new ChatResponse(answer).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
