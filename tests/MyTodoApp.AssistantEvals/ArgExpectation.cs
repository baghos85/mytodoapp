using System.Text.Json;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// What one argument of a tool call must be. Written in the eval file as:
/// <list type="bullet">
/// <item><c>"text"</c>: equal, ignoring case and surrounding spaces (ids, dates, views, priorities);</item>
/// <item><c>true</c> / <c>false</c>: that JSON boolean;</item>
/// <item><c>{ "contains": "milk" }</c>: a string containing it, ignoring case;</item>
/// <item><c>{ "oneOf": ["a", "b"] }</c>: equal to one of them, ignoring case;</item>
/// <item><c>{ "absent": true }</c>: not given (or <c>null</c>);</item>
/// <item><c>{ "present": true }</c>: given, any value;</item>
/// <item><c>"allowAbsent": true</c> next to <c>equals</c>, <c>contains</c> or <c>oneOf</c>: may also be left out.</item>
/// </list>
/// </summary>
internal sealed record ArgExpectation(
    string? EqualsText = null,
    bool? EqualsBool = null,
    string? Contains = null,
    IReadOnlyList<string>? OneOf = null,
    bool Absent = false,
    bool Present = false,
    bool AllowAbsent = false)
{
    private static readonly HashSet<string> Keys = ["equals", "contains", "oneOf", "absent", "present", "allowAbsent"];

    /// <exception cref="InvalidDataException">The expectation is not one of the forms above.</exception>
    public static ArgExpectation Parse(JsonElement json)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.String:
                return new(EqualsText: json.GetString());
            case JsonValueKind.True or JsonValueKind.False:
                return new(EqualsBool: json.GetBoolean());
            case JsonValueKind.Object:
                break;
            default:
                throw new InvalidDataException($"An argument expectation must be a string, a boolean or an object, not {json.ValueKind}.");
        }

        foreach (var property in json.EnumerateObject())
        {
            if (!Keys.Contains(property.Name))
            {
                throw new InvalidDataException($"Unknown key '{property.Name}' in an argument expectation.");
            }
        }

        var expectation = new ArgExpectation(
            EqualsText: StringOrNull(json, "equals"),
            Contains: StringOrNull(json, "contains"),
            OneOf: json.TryGetProperty("oneOf", out var oneOf)
                ? [.. oneOf.EnumerateArray().Select(v => v.GetString() ?? string.Empty)]
                : null,
            Absent: BoolOrFalse(json, "absent"),
            Present: BoolOrFalse(json, "present"),
            AllowAbsent: BoolOrFalse(json, "allowAbsent"));

        var valueChecks = (expectation.EqualsText is null ? 0 : 1)
            + (expectation.Contains is null ? 0 : 1)
            + (expectation.OneOf is null ? 0 : 1);
        if (expectation.Absent && (valueChecks > 0 || expectation.Present || expectation.AllowAbsent))
        {
            throw new InvalidDataException("'absent' can't be combined with other keys.");
        }

        if (valueChecks + (expectation.Absent ? 1 : 0) + (expectation.Present ? 1 : 0) != 1)
        {
            throw new InvalidDataException("An argument expectation needs exactly one of equals, contains, oneOf, absent, present.");
        }

        if (expectation.AllowAbsent && valueChecks == 0)
        {
            throw new InvalidDataException("'allowAbsent' needs equals, contains or oneOf.");
        }

        return expectation;
    }

    /// <summary>Why <paramref name="actual"/> doesn't match, or <c>null</c> when it does.</summary>
    /// <param name="actual">The value the model sent; <c>null</c> when it left the argument out or sent JSON null.</param>
    public string? Mismatch(JsonElement? actual)
    {
        if (actual is null)
        {
            return Absent || AllowAbsent ? null : "missing";
        }

        var value = actual.Value;
        if (Absent)
        {
            return $"should be left out, was {value.GetRawText()}";
        }

        if (Present)
        {
            return null;
        }

        if (EqualsBool is { } expectedBool)
        {
            return value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean() == expectedBool
                ? null
                : $"expected {(expectedBool ? "true" : "false")}, was {value.GetRawText()}";
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return $"expected a string, was {value.GetRawText()}";
        }

        var text = value.GetString()!.Trim();
        if (EqualsText is not null && !text.Equals(EqualsText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return $"expected \"{EqualsText}\", was \"{text}\"";
        }

        if (Contains is not null && !text.Contains(Contains, StringComparison.OrdinalIgnoreCase))
        {
            return $"expected to contain \"{Contains}\", was \"{text}\"";
        }

        if (OneOf is not null && !OneOf.Any(option => text.Equals(option.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return $"expected one of {string.Join(", ", OneOf.Select(o => $"\"{o}\""))}, was \"{text}\"";
        }

        return null;
    }

    private static string? StringOrNull(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static bool BoolOrFalse(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.GetBoolean();
}
