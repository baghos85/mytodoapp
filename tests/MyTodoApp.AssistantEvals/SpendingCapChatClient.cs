using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// Sits where the app's budget client sits, under function invocation, so it sees every model call of a case: it
/// counts the call against the <see cref="SpendingCap"/> first, then settles it with the reported tokens.
/// </summary>
internal sealed class SpendingCapChatClient(IChatClient model, SpendingCap cap, ModelPrices prices, ModelUsage usage)
    : DelegatingChatClient(model)
{
    /// <summary>The evals only stream, like the app; a call that isn't counted is never made.</summary>
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The evals only stream; use GetStreamingResponseAsync.");

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var sent = messages.ToList();
        var worst = SpendingCap.WorstCaseUsd(sent, options, prices);
        var reserved = cap.Reserve(worst);
        usage.Calls++;

        // Counted at worst case until usage is reported: a call that fails keeps it (the safe side).
        usage.CostUsd += worst;
        UsageDetails? reported = null;
        var settled = false;
        try
        {
            await foreach (var update in base.GetStreamingResponseAsync(sent, options, cancellationToken))
            {
                foreach (var content in update.Contents)
                {
                    if (content is UsageContent usageContent)
                    {
                        reported ??= new UsageDetails();
                        reported.Add(usageContent.Details);
                    }
                }

                yield return update;
            }

            if (reported is not null)
            {
                var input = reported.InputTokenCount ?? 0;
                var output = reported.OutputTokenCount ?? 0;
                var actual = prices.CostUsd(input, output);
                cap.Settle(reserved, actual);
                usage.InputTokens += input;
                usage.OutputTokens += output;
                usage.CostUsd += actual - worst;
                settled = true;
            }
        }
        finally
        {
            // Failed, stopped, or no usage reported: the worst case stays counted.
            if (!settled)
            {
                usage.CallsWithoutUsage++;
            }
        }
    }
}
