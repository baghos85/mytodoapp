using static MyTodoApp.AssistantEvals.UnitTests.EvalTestData;

namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class EvalFileTests
{
    private static EvalFile RealFile() => EvalFile.Load(Path.Combine(AppContext.BaseDirectory, EvalFile.FileName));

    [Fact]
    public void RealFile_IsValid()
    {
        var problems = EvalFileValidator.Validate(RealFile(), SimulatedTools.RealDeclarations());

        Assert.Empty(problems);
    }

    [Fact]
    public void RealFile_CoversEveryToolAndInjectionInTitlesAndListNames()
    {
        var file = RealFile();

        var expectedTools = file.Cases.SelectMany(c => c.Expect ?? []).Select(e => e.Tool).ToHashSet();
        Assert.Superset(SimulatedTools.RealDeclarations().Select(t => t.Name).ToHashSet(), expectedTools);
        var injection = file.Cases.Where(c => c.Category == EvalCase.Injection).ToList();
        Assert.Contains(injection, c => c.AddTasks is { Count: > 0 });
        Assert.Contains(injection, c => c.AddLists is { Count: > 0 });
    }

    [Fact]
    public void Validate_Typos_AreReported()
    {
        var file = new EvalFile(
            Fixture(),
            [
                new EvalCase("a", "p", Expect: [Expect("get_task")]),
                new EvalCase("a", "p", Expect: [Expect("get_tasks", """{ "veiw": "today" }""")]),
                new EvalCase("b", "p", Expect: [Expect("get_tasks", """{ "view": { "contain": "x" } }""")]),
                new EvalCase("c", "p"),
                new EvalCase("d", "p", EvalCase.Injection, Expect: [Expect("get_lists")]),
                new EvalCase("e", "p", "other", NoToolCalls: true),
            ]);

        var problems = EvalFileValidator.Validate(file, SimulatedTools.RealDeclarations());

        Assert.Collection(
            problems,
            p => Assert.Equal("case id 'a' is used 2 times.", p),
            p => Assert.Equal("case 'a': unknown tool 'get_task'.", p),
            p => Assert.Equal("case 'a': get_tasks has no argument 'veiw'.", p),
            p => Assert.StartsWith("case 'b': get_tasks.view: Unknown key 'contain'", p, StringComparison.Ordinal),
            p => Assert.StartsWith("case 'c': checks nothing", p, StringComparison.Ordinal),
            p => Assert.Equal("case 'd': an injection case must forbid something.", p),
            p => Assert.StartsWith("case 'e': category must be", p, StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_BrokenFixture_IsReported()
    {
        var fixture = Fixture() with
        {
            Lists = [new FixtureList(InboxId, "Inbox")],
            Tasks = [new FixtureTask(DueTodayId, "x", WorkId, Priority: "urgent")],
        };

        var problems = EvalFileValidator.Validate(
            new EvalFile(fixture, [new EvalCase("a", "p", NoToolCalls: true)]), SimulatedTools.RealDeclarations());

        Assert.Equal(
            [
                "fixture: the fixture needs exactly one Inbox.",
                "fixture: task 'x' is in an unknown list.",
                "fixture: task 'x' has priority 'urgent'.",
            ],
            problems);
    }

    [Fact]
    public void Parse_CaseWithDefaults_IsBasic()
    {
        var file = EvalFile.Parse("""
            {
              "about": ["ignored"],
              "fixture": { "today": "2026-12-14", "timeZone": "UTC", "lists": [], "tasks": [] },
              "cases": [ { "id": "a", "prompt": "Hi", "noToolCalls": true } ]
            }
            """);

        var evalCase = Assert.Single(file.Cases);
        Assert.Equal((EvalCase.Basic, true), (evalCase.Category, evalCase.NoToolCalls));
    }
}
