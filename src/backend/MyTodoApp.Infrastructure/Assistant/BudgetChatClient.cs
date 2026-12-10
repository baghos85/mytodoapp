using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// Layer 2 of the assistant pipeline, under function invocation (SPEC 11.2, 11.9): every model call is priced, its
/// worst case reserved, and afterwards settled to the real cost. Only "busy before any output" is refunded; a call that
/// fails or is cancelled otherwise keeps its reservation.
/// </summary>
internal sealed class BudgetChatClient(IChatClient model, IAssistantBudget budget, AssistantCost cost)
    : DelegatingChatClient(model)
{
    /// <summary>Not used by the assistant. It throws, so no call can bypass the budget.</summary>
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The assistant only streams; use GetStreamingResponseAsync.");

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var userId = AssistantChatOptions.GetUserId(options);
        var sent = messages.ToList();

        // Step 1: too much input throws here, before anything is reserved.
        var worst = cost.WorstCase(sent, options);

        // Step 2: a used-up limit throws AssistantLimitReachedException here; the model is not called.
        var reservation = await budget.ReserveAsync(userId, worst, cancellationToken);

        // Step 3. "options" is not null here: GetUserId found the user id in it.
        var forModel = AssistantChatOptions.WithoutUserId(options!);
        UsageDetails? usage = null;
        var anyOutput = false;
        await using var updates = base.GetStreamingResponseAsync(sent, forModel, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            // C# allows no "yield return" inside a try that has a catch, so only the wait is in the try.
            bool hasUpdate;
            try
            {
                hasUpdate = await updates.MoveNextAsync();
            }
            catch (AssistantBusyException) when (!anyOutput)
            {
                // Step 4: nothing was produced, so nothing was paid.
                await budget.RefundAsync(reservation, cancellationToken);
                throw;
            }

            if (!hasUpdate)
            {
                break;
            }

            anyOutput = true;
            foreach (var content in updates.Current.Contents)
            {
                if (content is UsageContent reported)
                {
                    usage ??= new UsageDetails();
                    usage.Add(reported.Details);
                }
            }

            yield return updates.Current;
        }

        // Step 5: only a normal end with reported usage is settled; otherwise the reservation stays.
        if (usage is not null)
        {
            await budget.SettleAsync(reservation, cost.Actual(usage), cancellationToken);
        }
    }
}
