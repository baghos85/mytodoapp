using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace MyTodoApp.AssistantEvals.UnitTests;

/// <summary>A pretend model: plays one prepared answer per call, in order, and remembers what it was sent.</summary>
internal sealed class ScriptedModel(params ScriptedModel.Answer[] answers) : IChatClient
{
    private readonly Queue<Answer> _answers = new(answers);

    public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

    public List<ChatOptions?> Options { get; } = [];

    public static Answer Text(string text, long input = 1_000, long output = 50) =>
        new([new TextContent(text)], new UsageDetails { InputTokenCount = input, OutputTokenCount = output });

    public static Answer Call(string tool, Dictionary<string, object?>? args = null, long input = 1_000, long output = 50) =>
        new(
            [new FunctionCallContent($"call-{Guid.NewGuid():N}", tool, args ?? [])],
            new UsageDetails { InputTokenCount = input, OutputTokenCount = output });

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The evals only stream.");

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Requests.Add(messages.ToList());
        Options.Add(options);
        var answer = _answers.Dequeue();
        await Task.Yield();
        if (answer.Throw is not null)
        {
            throw answer.Throw;
        }

        yield return new ChatResponseUpdate(ChatRole.Assistant, [.. answer.Contents]);
        if (answer.Usage is not null)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(answer.Usage)]);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    internal sealed record Answer(IReadOnlyList<AIContent> Contents, UsageDetails? Usage, Exception? Throw = null)
    {
        public static Answer Failing(Exception exception) => new([], null, exception);

        public Answer WithoutUsage() => this with { Usage = null };
    }
}
