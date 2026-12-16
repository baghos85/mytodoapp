using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace MyTodoApp.AssistantEvals;

/// <summary>Prices of one model in USD per million tokens, like <c>Assistant:InputUsdPerMillionTokens</c> (SPEC 11.11).</summary>
internal sealed record ModelPrices(decimal InputUsdPerMillionTokens, decimal OutputUsdPerMillionTokens)
{
    public decimal CostUsd(long inputTokens, long outputTokens) =>
        ((inputTokens * InputUsdPerMillionTokens) + (outputTokens * OutputUsdPerMillionTokens)) / 1_000_000m;
}

/// <summary>Thrown before a model call that could take the run over its cap; the call is not made.</summary>
internal sealed class SpendingCapReachedException(decimal capUsd, decimal spentUsd, decimal worstCaseUsd)
    : Exception($"The spending cap of ${capUsd:0.00} would be exceeded: ${spentUsd:0.0000} spent, the next call may cost up to ${worstCaseUsd:0.0000}.");

/// <summary>
/// The run's hard spending cap, across all models. Like the app's budget (SPEC 11.9): before each call the worst case is
/// counted (every input byte as a token, plus 2,000, plus the full output limit), and afterwards replaced by the cost
/// from the reported tokens. A call that fails, or reports no usage, keeps its worst case. So the total counted is never
/// below what was really spent, as long as a token is at least one byte.
/// </summary>
internal sealed class SpendingCap(decimal capUsd)
{
    /// <summary>Covers what the provider adds to every call that we can't see (the same as the app's budget).</summary>
    public const int HiddenOverheadBytes = 2_000;

    public decimal CapUsd { get; } = capUsd > 0 ? capUsd : throw new ArgumentOutOfRangeException(nameof(capUsd), "The cap must be above 0.");

    public decimal SpentUsd { get; private set; }

    /// <summary>Counts the worst case of a call, or throws if it would pass the cap.</summary>
    /// <returns>The amount counted, to settle later.</returns>
    /// <exception cref="SpendingCapReachedException">The call must not be made.</exception>
    public decimal Reserve(decimal worstCaseUsd)
    {
        if (SpentUsd + worstCaseUsd > CapUsd)
        {
            throw new SpendingCapReachedException(CapUsd, SpentUsd, worstCaseUsd);
        }

        SpentUsd += worstCaseUsd;
        return worstCaseUsd;
    }

    /// <summary>Replaces a reserved worst case with the real cost.</summary>
    public void Settle(decimal reservedUsd, decimal actualUsd) => SpentUsd += actualUsd - reservedUsd;

    /// <summary>The most one call can cost.</summary>
    public static decimal WorstCaseUsd(IEnumerable<ChatMessage> messages, ChatOptions? options, ModelPrices prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        var maxOutputTokens = options?.MaxOutputTokens
            ?? throw new InvalidOperationException("A model call needs MaxOutputTokens, or its cost has no upper bound.");
        return prices.CostUsd(InputBytes(messages, options) + HiddenOverheadBytes, maxOutputTokens);
    }

    /// <summary>
    /// The UTF-8 bytes of everything sent: messages as JSON, instructions, and each tool's name, description and
    /// schema. JSON adds quotes and escapes, so this only ever counts too much.
    /// </summary>
    public static long InputBytes(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        long bytes = JsonSerializer.SerializeToUtf8Bytes(messages.ToList(), AIJsonUtilities.DefaultOptions).Length;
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
}

/// <summary>What one model used in a run: for the results table.</summary>
internal sealed class ModelUsage
{
    public int Calls { get; set; }

    public long InputTokens { get; set; }

    public long OutputTokens { get; set; }

    /// <summary>Real cost from reported tokens, plus the worst case of calls that reported none.</summary>
    public decimal CostUsd { get; set; }

    /// <summary>Calls that ended without reported usage (failed, stopped, or none sent): counted at worst case.</summary>
    public int CallsWithoutUsage { get; set; }
}
