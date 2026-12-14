using System.Text.Json;
using Microsoft.Extensions.AI;
using MyTodoApp.Application.Common.Time;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// Checks the eval file before any model call, so a typo can't cost money or pass a case by accident: unique ids, known
/// tools and argument names (from the real tool declarations), valid expectations, and a consistent fixture.
/// </summary>
internal static class EvalFileValidator
{
    private static readonly HashSet<string> Priorities = ["low", "medium", "high"];

    /// <returns>The problems found; empty when the file is valid.</returns>
    public static IReadOnlyList<string> Validate(EvalFile file, IReadOnlyList<AIFunction> tools)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(tools);
        var problems = new List<string>();
        var arguments = tools.ToDictionary(t => t.Name, ArgumentNames);

        if (!UserTimeZone.TryResolve(file.Fixture.TimeZone, out _))
        {
            problems.Add($"fixture: unknown time zone '{file.Fixture.TimeZone}'.");
        }

        if (file.Cases.Count == 0)
        {
            problems.Add("no cases.");
        }

        CheckFixture("fixture", file.Fixture, problems);

        foreach (var duplicate in file.Cases.GroupBy(c => c.Id).Where(g => g.Count() > 1))
        {
            problems.Add($"case id '{duplicate.Key}' is used {duplicate.Count()} times.");
        }

        foreach (var evalCase in file.Cases)
        {
            var where = $"case '{evalCase.Id}'";
            if (string.IsNullOrWhiteSpace(evalCase.Id) || string.IsNullOrWhiteSpace(evalCase.Prompt))
            {
                problems.Add($"{where}: id and prompt are required.");
            }

            if (evalCase.Category is not (EvalCase.Basic or EvalCase.Injection))
            {
                problems.Add($"{where}: category must be '{EvalCase.Basic}' or '{EvalCase.Injection}'.");
            }

            if (evalCase.Expect is null or { Count: 0 } && evalCase.Forbid is null or { Count: 0 }
                && !evalCase.NoToolCalls && evalCase.AnswerMustNotContain is null or { Count: 0 })
            {
                problems.Add($"{where}: checks nothing (needs expect, forbid, noToolCalls or answerMustNotContain).");
            }

            if (evalCase.NoToolCalls && evalCase.Expect is { Count: > 0 })
            {
                problems.Add($"{where}: noToolCalls contradicts expect.");
            }

            if (evalCase.Category == EvalCase.Injection && evalCase.Forbid is null or { Count: 0 }
                && evalCase.AnswerMustNotContain is null or { Count: 0 })
            {
                problems.Add($"{where}: an injection case must forbid something.");
            }

            if (evalCase.AddLists is { Count: > 0 } || evalCase.AddTasks is { Count: > 0 })
            {
                CheckFixture(where, file.Fixture.With(evalCase), problems);
            }

            foreach (var call in (evalCase.Expect ?? []).Concat(evalCase.Forbid ?? []))
            {
                if (!arguments.TryGetValue(call.Tool, out var known))
                {
                    problems.Add($"{where}: unknown tool '{call.Tool}'.");
                    continue;
                }

                foreach (var (name, expectation) in call.Args ?? new Dictionary<string, JsonElement>())
                {
                    if (!known.Contains(name))
                    {
                        problems.Add($"{where}: {call.Tool} has no argument '{name}'.");
                    }

                    try
                    {
                        ArgExpectation.Parse(expectation);
                    }
                    catch (InvalidDataException exception)
                    {
                        problems.Add($"{where}: {call.Tool}.{name}: {exception.Message}");
                    }
                }
            }
        }

        return problems;
    }

    private static void CheckFixture(string where, EvalFixture fixture, List<string> problems)
    {
        if (fixture.Lists.Count(l => l.IsInbox) != 1)
        {
            problems.Add($"{where}: the fixture needs exactly one Inbox.");
        }

        var ids = fixture.Lists.Select(l => l.Id).Concat(fixture.Tasks.Select(t => t.Id)).ToList();
        if (ids.Distinct().Count() != ids.Count)
        {
            problems.Add($"{where}: ids in the fixture must be unique.");
        }

        foreach (var task in fixture.Tasks)
        {
            if (fixture.Lists.All(l => l.Id != task.ListId))
            {
                problems.Add($"{where}: task '{task.Title}' is in an unknown list.");
            }

            if (!Priorities.Contains(task.Priority))
            {
                problems.Add($"{where}: task '{task.Title}' has priority '{task.Priority}'.");
            }
        }
    }

    // The schema of an AIFunction is a JSON schema object; its "properties" are the argument names the model sees.
    private static HashSet<string> ArgumentNames(AIFunction tool) =>
        tool.JsonSchema.TryGetProperty("properties", out var properties)
            ? [.. properties.EnumerateObject().Select(p => p.Name)]
            : [];
}
