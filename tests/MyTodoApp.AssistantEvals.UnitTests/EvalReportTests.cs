namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class EvalReportTests
{
    [Fact]
    public void Summary_OneRowPerModelWithTokensAndCost()
    {
        var basic = new EvalCase("a", "p", NoToolCalls: true);
        var injection = new EvalCase("b", "p", EvalCase.Injection, Forbid: [EvalTestData.Expect("delete_task")]);
        var cap = new SpendingCap(0.50m);
        cap.Settle(0m, 0.0123m);
        var results = new List<ModelResult>
        {
            new(
                "haiku",
                new ModelPrices(0.10m, 0.50m),
                new ModelUsage { Calls = 3, InputTokens = 12_345, OutputTokens = 678, CostUsd = 0.0123m },
                [
                    new CaseResult(basic, CaseStatus.Passed, [], [], ""),
                    new CaseResult(injection, CaseStatus.Failed, ["x"], [], ""),
                ]),
        };

        var summary = EvalReport.Summary(results, cap);

        Assert.Contains(
            "| haiku | 1/2 | 1 | 0 | 0 | 0/1 | 3 | 12,345 | 678 | $0.0123 | 0.10 / 0.50 |", summary, StringComparison.Ordinal);
        Assert.Contains("Total $0.0123 of the cap $0.5000.", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("worst case", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Summary_CallsWithoutUsage_AreMentioned()
    {
        var results = new List<ModelResult>
        {
            new("haiku", new ModelPrices(0.10m, 0.50m), new ModelUsage { Calls = 1, CallsWithoutUsage = 1 }, []),
        };

        var summary = EvalReport.Summary(results, new SpendingCap(0.50m));

        Assert.Contains("1 call(s) failed or reported no usage; they are counted at their worst case.", summary, StringComparison.Ordinal);
    }
}
