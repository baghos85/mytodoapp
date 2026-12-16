using System.Text.Json;

namespace MyTodoApp.AssistantEvals.UnitTests;

internal static class EvalTestData
{
    public static readonly Guid InboxId = Guid.Parse("01900000-0000-7000-8000-0000000000a1");
    public static readonly Guid WorkId = Guid.Parse("01900000-0000-7000-8000-0000000000a3");
    public static readonly Guid DueTodayId = Guid.Parse("01900000-0000-7000-8000-0000000000b1");
    public static readonly Guid DueLaterId = Guid.Parse("01900000-0000-7000-8000-0000000000b2");
    public static readonly Guid DoneId = Guid.Parse("01900000-0000-7000-8000-0000000000b3");
    public static readonly DateOnly Today = new(2026, 12, 14);

    public static EvalFixture Fixture() => new(
        Today,
        "Europe/Paris",
        [new FixtureList(InboxId, "Inbox", IsInbox: true), new FixtureList(WorkId, "Work")],
        [
            new FixtureTask(DueTodayId, "Dentist", InboxId, Today, "high"),
            new FixtureTask(DueLaterId, "Write report", WorkId, Today.AddDays(2)),
            new FixtureTask(DoneId, "Call the bank", WorkId, Today.AddDays(-4), Done: true),
        ]);

    /// <summary>A call pattern from JSON, the way the eval file writes it.</summary>
    public static CallExpectation Expect(string tool, string? argsJson = null) =>
        new(tool, argsJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argsJson));

    public static RecordedCall Call(string tool, string argsJson = "{}") =>
        new(tool, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argsJson)!);

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
