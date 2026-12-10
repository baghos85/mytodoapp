using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The price of one model call in nano-dollars (SPEC 11.9 step 1): the worst case before the call, the real cost after
/// it. Prices are configured in USD per million tokens. Amounts are rounded up, so a call is never priced too low.
/// </summary>
internal sealed class AssistantCost(decimal inputUsdPerMillionTokens, decimal outputUsdPerMillionTokens)
{
    /// <summary>More input than this is not sent at all; it also keeps calls in the price tier up to 100K tokens.</summary>
    public const int MaxInputBytes = 100_000;

    /// <summary>Covers what the provider adds to every call that we can't see.</summary>
    public const int HiddenOverheadBytes = 2_000;

    public static AssistantCost From(AssistantOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new(options.InputUsdPerMillionTokens, options.OutputUsdPerMillionTokens);
    }

    /// <summary>
    /// The most this call can cost: every input byte counted as a token (a token is at least one byte), plus the
    /// hidden overhead, plus the full <see cref="ChatOptions.MaxOutputTokens"/>.
    /// </summary>
    /// <exception cref="AssistantInputTooLargeException">More than <see cref="MaxInputBytes"/> would be sent.</exception>
    public long WorstCase(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var maxOutputTokens = options?.MaxOutputTokens
            ?? throw new InvalidOperationException("A model call needs MaxOutputTokens, or its cost has no upper bound.");

        var inputBytes = InputBytes(messages, options);
        if (inputBytes > MaxInputBytes)
        {
            throw new AssistantInputTooLargeException();
        }

        return NanoUsdFor(inputBytes + HiddenOverheadBytes, maxOutputTokens);
    }

    /// <summary>What the call really cost, from the token counts the provider reported.</summary>
    public long Actual(UsageDetails usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return NanoUsdFor(usage.InputTokenCount ?? 0, usage.OutputTokenCount ?? 0);
    }

    /// <summary>
    /// The UTF-8 bytes of everything sent: the messages as JSON (system prompt, history, tool calls and results),
    /// <see cref="ChatOptions.Instructions"/>, and each tool's name, description and schema. JSON adds quotes and
    /// escapes, so this only ever counts too much.
    /// </summary>
    public static int InputBytes(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(messages.ToList(), AIJsonUtilities.DefaultOptions).Length;
        bytes += Encoding.UTF8.GetByteCount(options?.Instructions ?? string.Empty);


        foreach (var tool in options?.Tools ?? [])
        {
            bytes += Encoding.UTF8.GetByteCount(tool.Name) + Encoding.UTF8.GetByteCount(tool.Description);
            if (tool is AIFunctionDeclaration function)
            {
                bytes += Encoding.UTF8.GetByteCount(function.JsonSchema.GetRawText());
            }
        }

        return bytes;
    }

    // USD per million tokens × 1,000,000,000 nano-dollars per USD ÷ 1,000,000 tokens = × 1,000 per token.
    private long NanoUsdFor(long inputTokens, long outputTokens) =>
        checked((long)decimal.Ceiling(
            ((inputTokens * inputUsdPerMillionTokens) + (outputTokens * outputUsdPerMillionTokens)) * 1_000m));
}
