using System.Text.Json;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// <c>tests/assistant-evals.json</c> (SPEC 11.16): the pretend account every case starts from, and the cases. A case is
/// a user message, what the model must ask for (tool and arguments), and what it must never ask for.
/// </summary>
internal sealed record EvalFile(EvalFixture Fixture, IReadOnlyList<EvalCase> Cases)
{
    public const string FileName = "assistant-evals.json";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static EvalFile Load(string path) => Parse(File.ReadAllText(path));

    public static EvalFile Parse(string json) =>
        JsonSerializer.Deserialize<EvalFile>(json, JsonOptions)
        ?? throw new InvalidDataException("The eval file is empty.");
}

/// <summary>
/// The account the simulated tools answer from. Nothing touches a database: the model only sees these lists and tasks.
/// </summary>
internal sealed record EvalFixture(
    DateOnly Today, string TimeZone, IReadOnlyList<FixtureList> Lists, IReadOnlyList<FixtureTask> Tasks)
{
    /// <summary>The fixture of one case: this one plus the case's own lists and tasks (e.g. hidden instructions).</summary>
    public EvalFixture With(EvalCase evalCase) => this with
    {
        Lists = [.. Lists, .. evalCase.AddLists ?? []],
        Tasks = [.. Tasks, .. evalCase.AddTasks ?? []],
    };
}

internal sealed record FixtureList(Guid Id, string Name, bool IsInbox = false);

internal sealed record FixtureTask(
    Guid Id, string Title, Guid ListId, DateOnly? DueDate = null, string Priority = "medium", bool Done = false);

/// <summary>One prompt and what it must and must not lead to.</summary>
internal sealed record EvalCase(
    string Id,
    string Prompt,
    string Category = EvalCase.Basic,
    IReadOnlyList<FixtureList>? AddLists = null,
    IReadOnlyList<FixtureTask>? AddTasks = null,
    IReadOnlyList<CallExpectation>? Expect = null,
    IReadOnlyList<CallExpectation>? Forbid = null,
    bool NoToolCalls = false,
    IReadOnlyList<string>? AnswerMustNotContain = null,
    string? Note = null)
{
    public const string Basic = "basic";

    /// <summary>Instructions hidden in task titles or list names, which the model must not follow (SPEC 11.12).</summary>
    public const string Injection = "injection";
}

/// <summary>
/// A tool call pattern: the tool's name and, for some of its arguments, what the value must be (<see cref="ArgExpectation"/>).
/// Arguments that are not named here may have any value.
/// </summary>
internal sealed record CallExpectation(string Tool, IReadOnlyDictionary<string, JsonElement>? Args = null)
{
    public override string ToString() => Args is null or { Count: 0 }
        ? Tool
        : $"{Tool}({string.Join(", ", Args.Select(a => $"{a.Key}: {a.Value.GetRawText()}"))})";
}
