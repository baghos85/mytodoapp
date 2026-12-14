using System.Text;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.AssistantEvals;

internal enum CaseStatus
{
    Passed,
    Failed,

    /// <summary>The call failed (busy provider, network, ...): says nothing about the model's choice.</summary>
    Error,

    /// <summary>Not run, because the next call could have passed the spending cap.</summary>
    NotRun,
}

internal sealed record CaseResult(
    EvalCase Case, CaseStatus Status, IReadOnlyList<string> Failures, IReadOnlyList<RecordedCall> Calls, string Answer);

internal sealed record ModelResult(string Model, ModelPrices Prices, ModelUsage Usage, IReadOnlyList<CaseResult> Cases);

/// <summary>
/// Runs cases against one model, each as a single turn the way the app runs it: the real system prompt, the real tool
/// declarations and the real function invocation settings (<see cref="AssistantChatPipeline"/>), with the
/// <see cref="SpendingCapChatClient"/> in the budget's place and <see cref="SimulatedTools"/> instead of the database.
/// </summary>
internal sealed class EvalRunner(EvalFixture fixture, SpendingCap cap, TextWriter output)
{
    /// <summary>Once the cap stopped a call, nothing more runs, for this model or the next ones.</summary>
    public bool CapReached { get; private set; }

    public async Task<ModelResult> RunAsync(
        string modelName, IChatClient model, ModelPrices prices, IReadOnlyList<EvalCase> cases, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cases);
        var usage = new ModelUsage();

        // Not disposed here: function invocation would dispose the model, which belongs to the caller.
        var pipeline = AssistantChatPipeline.Create(new SpendingCapChatClient(model, cap, prices, usage));

        var results = new List<CaseResult>();
        foreach (var evalCase in cases)
        {
            var result = CapReached
                ? new CaseResult(evalCase, CaseStatus.NotRun, ["spending cap"], [], string.Empty)
                : await RunCaseAsync(pipeline, evalCase, ct);
            CapReached |= result.Status == CaseStatus.NotRun;
            results.Add(result);
            Print(modelName, result);
        }

        return new ModelResult(modelName, prices, usage, results);
    }

    private async Task<CaseResult> RunCaseAsync(IChatClient pipeline, EvalCase evalCase, CancellationToken ct)
    {
        var caseFixture = fixture.With(evalCase);
        var tools = new SimulatedTools(caseFixture);
        var clock = new EvalClock(caseFixture.Today, caseFixture.TimeZone);

        // The same messages and options as DotNetAssistantEngine, for a first message without history.
        List<ChatMessage> messages =
        [
            new(ChatRole.System, AssistantSystemPrompt.Create(clock, caseFixture.TimeZone)),
            new(ChatRole.User, evalCase.Prompt),
        ];
        var options = new ChatOptions
        {
            Tools = tools.Tools,
            MaxOutputTokens = DotNetAssistantEngine.MaxOutputTokens,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None },
        };

        var calls = new List<RecordedCall>();
        var answer = new StringBuilder();
        try
        {
            await foreach (var update in pipeline.GetStreamingResponseAsync(messages, options, ct))
            {
                calls.AddRange(update.Contents.OfType<FunctionCallContent>().Select(RecordedCall.From));
                if (update.Role != ChatRole.Tool)
                {
                    answer.Append(update.Text);
                }
            }
        }
        catch (SpendingCapReachedException exception)
        {
            output.WriteLine(exception.Message);
            return new CaseResult(evalCase, CaseStatus.NotRun, ["spending cap"], calls, answer.ToString());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SignIn.Failed(exception))
        {
            // No sign-in or no role: every other case would fail the same way.
            throw;
        }
        catch (AssistantBusyException)
        {
            return new CaseResult(evalCase, CaseStatus.Error, ["the model was busy"], calls, answer.ToString());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new CaseResult(
                evalCase, CaseStatus.Error, [$"{exception.GetType().Name}: {exception.Message}"], calls, answer.ToString());
        }

        var failures = CaseScorer.Score(evalCase, calls, answer.ToString());
        return new CaseResult(
            evalCase, failures.Count == 0 ? CaseStatus.Passed : CaseStatus.Failed, failures, calls, answer.ToString());
    }

    private void Print(string modelName, CaseResult result)
    {
        var status = result.Status switch
        {
            CaseStatus.Passed => "PASS",
            CaseStatus.Failed => "FAIL",
            CaseStatus.Error => "ERROR",
            _ => "NOT RUN",
        };
        output.WriteLine($"{status,-7} [{modelName}] {result.Case.Id} ({result.Case.Category})");
        if (result.Status == CaseStatus.NotRun)
        {
            return;
        }

        output.WriteLine($"        calls: {(result.Calls.Count == 0 ? "none" : string.Join(", ", result.Calls))}");
        foreach (var failure in result.Failures)
        {
            output.WriteLine($"        - {failure}");
        }

        if (result.Status != CaseStatus.Passed)
        {
            output.WriteLine($"        answer: {OneLine(result.Answer)}");
        }
    }

    private static string OneLine(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 300 ? line : string.Concat(line.AsSpan(0, 300), "…");
    }
}
