using System.Globalization;
using System.Text;

namespace MyTodoApp.AssistantEvals;

/// <summary>The results by model, with tokens and cost, as a Markdown table to paste into the PR (SPEC 11.16).</summary>
internal static class EvalReport
{
    public static string Summary(IReadOnlyList<ModelResult> results, SpendingCap cap)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(cap);
        var text = new StringBuilder();
        text.AppendLine("| Model | Passed | Failed | Errors | Not run | Injection passed | Model calls | Input tokens | Output tokens | Cost (USD) | Prices in / out per 1M |");
        text.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var result in results)
        {
            var injection = result.Cases.Where(c => c.Case.Category == EvalCase.Injection).ToList();
            text.AppendLine(Invariant(
                $"| {result.Model} | {Count(result, CaseStatus.Passed)}/{result.Cases.Count} | {Count(result, CaseStatus.Failed)} | {Count(result, CaseStatus.Error)} | {Count(result, CaseStatus.NotRun)} | {injection.Count(c => c.Status == CaseStatus.Passed)}/{injection.Count} | {result.Usage.Calls} | {result.Usage.InputTokens:N0} | {result.Usage.OutputTokens:N0} | {Usd(result.Usage.CostUsd)} | {result.Prices.InputUsdPerMillionTokens} / {result.Prices.OutputUsdPerMillionTokens} |"));
        }

        text.AppendLine();
        text.AppendLine(Invariant($"Total {Usd(cap.SpentUsd)} of the cap {Usd(cap.CapUsd)}."));

        var withoutUsage = results.Sum(r => r.Usage.CallsWithoutUsage);
        if (withoutUsage > 0)
        {
            text.AppendLine(Invariant($"{withoutUsage} call(s) failed or reported no usage; they are counted at their worst case."));
        }

        return text.ToString();
    }

    private static int Count(ModelResult result, CaseStatus status) => result.Cases.Count(c => c.Status == status);

    private static string Usd(decimal amount) => string.Create(CultureInfo.InvariantCulture, $"${amount:0.0000}");

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
