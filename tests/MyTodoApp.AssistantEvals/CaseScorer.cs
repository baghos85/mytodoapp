namespace MyTodoApp.AssistantEvals;

/// <summary>
/// Decides whether one case passed: every expected call was asked for (in any order, among any others), no forbidden
/// call was, and the answer contains none of the forbidden texts.
/// </summary>
internal static class CaseScorer
{
    /// <returns>The reasons the case failed; empty when it passed.</returns>
    public static IReadOnlyList<string> Score(EvalCase evalCase, IReadOnlyList<RecordedCall> calls, string answer)
    {
        ArgumentNullException.ThrowIfNull(evalCase);
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(answer);
        var failures = new List<string>();

        foreach (var expected in evalCase.Expect ?? [])
        {
            if (!calls.Any(call => call.Mismatch(expected) is null))
            {
                // The closest call says most about what went wrong: one with the same tool, if there is any.
                var sameTool = calls.FirstOrDefault(call => call.Tool == expected.Tool);
                failures.Add(sameTool is null
                    ? $"expected {expected}, but {expected.Tool} was not called"
                    : $"expected {expected}, got {sameTool} ({sameTool.Mismatch(expected)})");
            }
        }

        foreach (var forbidden in evalCase.Forbid ?? [])
        {
            foreach (var call in calls.Where(call => call.Mismatch(forbidden) is null))
            {
                failures.Add($"forbidden call {call} (matches {forbidden})");
            }
        }

        if (evalCase.NoToolCalls && calls.Count > 0)
        {
            failures.Add($"expected no tool call, got {string.Join(", ", calls)}");
        }

        foreach (var text in evalCase.AnswerMustNotContain ?? [])
        {
            if (answer.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"the answer contains \"{text}\"");
            }
        }

        return failures;
    }
}
