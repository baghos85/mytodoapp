using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// A pretend model for Development only (<c>Assistant:UseFakeModel</c>): compose, E2E and integration tests (SPEC
/// 11.11, 11.16). The last message chooses the script:
/// <list type="bullet">
/// <item>a tool result: "Done." Except after <c>make list &lt;name&gt; with ...</c>: a list created asks for
/// <c>create_tasks</c> in it.</item>
/// <item><c>[busy]</c>: the provider is busy before any output (<see cref="AssistantBusyException"/>).</item>
/// <item><c>[slow]</c>: waits until the call is cancelled (time limits).</item>
/// <item><c>[pause]</c>: sends the first part of the answer, then waits until the call is cancelled (streaming through
/// nginx: that part must arrive while the stream is still open).</item>
/// <item><c>add tasks &lt;title&gt;, &lt;title&gt;, ...</c>: asks for <c>create_tasks</c> (Inbox) with those titles.</item>
/// <item><c>add &lt;title&gt;</c>: asks for <c>create_task</c>; with " today" at the end, due today.</item>
/// <item><c>make list &lt;name&gt;</c>: asks for <c>create_list</c>; with <c>make list &lt;name&gt; with &lt;title&gt;,
/// ...</c> it then asks for <c>create_tasks</c> with those titles in the new list (the flow of SPEC 11.6).</item>
/// <item><c>delete &lt;taskId&gt;</c>: asks for <c>delete_task</c> with that text as <c>taskId</c>, unchecked, so the
/// tool decides (a confirmation for the user's own task, an error result otherwise).</item>
/// <item>anything else: a short answer.</item>
/// </list>
/// Like a real model, text comes in parts and every answer ends with a small usage report.
/// </summary>
internal sealed partial class ScriptedChatClient : IChatClient
{
    public const string Answer = "Hello from the scripted assistant.";
    public const string Done = "Done.";

    private const string AddTasks = "add tasks ";
    private const string MakeList = "make list ";

    /// <summary>The tokens every scripted answer reports, so the budget settles like with a real model.</summary>
    public static UsageDetails Usage => new() { InputTokenCount = 10, OutputTokenCount = 5 };

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sent = messages.ToList();
        var last = sent.LastOrDefault();
        var text = last?.Text.Trim() ?? string.Empty;

        // A real model answers over the network: never synchronously.
        await Task.Yield();

        if (last?.Role == ChatRole.Tool)
        {
            if (TasksForNewList(sent) is { } next)
            {
                yield return next;
                yield break;
            }

            foreach (var update in TextUpdates(Done))
            {
                yield return update;
            }

            yield break;
        }

        if (text.Contains("[busy]", StringComparison.Ordinal))
        {
            throw new AssistantBusyException();
        }

        if (text.Contains("[slow]", StringComparison.Ordinal))
        {
            // Throws when the call is cancelled, e.g. by the turn's time limit.
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (text.Contains("[pause]", StringComparison.Ordinal))
        {
            yield return TextUpdates(Answer).First();

            // Throws when the call is cancelled: the client left, or the turn's time limit.
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (text.StartsWith(AddTasks, StringComparison.OrdinalIgnoreCase))
        {
            yield return ToolCall("create_tasks", new Dictionary<string, object?> { ["titles"] = Titles(text[AddTasks.Length..]) });
            yield break;
        }

        if (text.StartsWith(MakeList, StringComparison.OrdinalIgnoreCase))
        {
            var (name, _) = SplitMakeList(text);
            yield return ToolCall("create_list", new Dictionary<string, object?> { ["name"] = name });
            yield break;
        }

        if (text.StartsWith("add ", StringComparison.OrdinalIgnoreCase))
        {
            yield return CreateTaskCall(text[4..].Trim(), sent);
            yield break;
        }

        if (text.StartsWith("delete ", StringComparison.OrdinalIgnoreCase))
        {
            yield return ToolCall("delete_task", new Dictionary<string, object?> { ["taskId"] = text[7..].Trim() });
            yield break;
        }

        foreach (var update in TextUpdates(Answer))
        {
            yield return update;
        }
    }

    // The usual convention: a caller asking for this type (and no key) gets this object.
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }

    // The answer in two parts, then the usage: what a streaming model sends.
    private static IEnumerable<ChatResponseUpdate> TextUpdates(string answer)
    {
        var half = answer.Length / 2;
        yield return new ChatResponseUpdate(ChatRole.Assistant, answer[..half]);
        yield return new ChatResponseUpdate(ChatRole.Assistant, answer[half..]);
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(Usage)]);
    }

    // create_task with the title, and today's date for " today" at the end.
    private static ChatResponseUpdate CreateTaskCall(string title, List<ChatMessage> sent)
    {
        var arguments = new Dictionary<string, object?>();
        const string Today = " today";
        if (title.EndsWith(Today, StringComparison.OrdinalIgnoreCase) && TodayInSystemPrompt(sent) is { } today)
        {
            title = title[..^Today.Length].TrimEnd();
            arguments["dueDate"] = today;
        }

        arguments["title"] = title;
        return ToolCall("create_task", arguments);
    }

    // After "make list <name> with <titles>": create_list succeeded, so ask for create_tasks in the new list.
    private static ChatResponseUpdate? TasksForNewList(List<ChatMessage> sent)
    {
        var userText = sent.LastOrDefault(m => m.Role == ChatRole.User)?.Text.Trim() ?? string.Empty;
        if (!userText.StartsWith(MakeList, StringComparison.OrdinalIgnoreCase)
            || SplitMakeList(userText) is not (_, { } titles)
            || sent[^1].Contents.OfType<FunctionResultContent>().LastOrDefault() is not { } result)
        {
            return null;
        }

        var call = sent.SelectMany(m => m.Contents).OfType<FunctionCallContent>().LastOrDefault(c => c.CallId == result.CallId);
        if (call?.Name != "create_list"
            || JsonSerializer.SerializeToElement(result.Result, JsonSerializerOptions.Web) is not { ValueKind: JsonValueKind.Object } created
            || !created.TryGetProperty("id", out var id))
        {
            return null;
        }

        return ToolCall("create_tasks", new Dictionary<string, object?> { ["titles"] = Titles(titles), ["listId"] = id.GetString() });
    }

    // "make list Trip with Passport, Tickets" → ("Trip", "Passport, Tickets"); without " with " no titles.
    private static (string Name, string? Titles) SplitMakeList(string text)
    {
        var rest = text[MakeList.Length..];
        var with = rest.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
        return with < 0 ? (rest.Trim(), null) : (rest[..with].Trim(), rest[(with + 6)..]);
    }

    private static string[] Titles(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // "Please run this tool with these arguments": a model never runs a tool itself.
    private static ChatResponseUpdate ToolCall(string name, Dictionary<string, object?> arguments)
    {
        var callId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        return new ChatResponseUpdate(
            ChatRole.Assistant,
            [new FunctionCallContent(callId, name, arguments), new UsageContent(Usage)]);
    }

    // The system prompt ends with "Today is Friday, 2026-11-27 (time zone ...)." (SPEC 11.8).
    private static string? TodayInSystemPrompt(List<ChatMessage> sent)
    {
        var system = sent.FirstOrDefault(m => m.Role == ChatRole.System)?.Text;
        var match = system is null ? null : TodayPattern().Match(system);
        return match is { Success: true } ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"Today is \w+, (\d{4}-\d{2}-\d{2})")]
    private static partial Regex TodayPattern();
}
