using System.Text.Json;
using Microsoft.Extensions.AI;

namespace MyTodoApp.AssistantEvals;

/// <summary>A tool call the model asked for: its name and arguments as JSON. JSON <c>null</c> counts as left out.</summary>
internal sealed record RecordedCall(string Tool, IReadOnlyDictionary<string, JsonElement> Args)
{
    public static RecordedCall From(FunctionCallContent call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (name, value) in call.Arguments ?? new Dictionary<string, object?>())
        {
            var json = value as JsonElement? ?? JsonSerializer.SerializeToElement(value, AIJsonUtilities.DefaultOptions);
            if (json.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                args[name] = json;
            }
        }

        return new RecordedCall(call.Name, args);
    }

    /// <summary>The arguments as JSON object members, for messages.</summary>
    public override string ToString() =>
        $"{Tool}({string.Join(", ", Args.Select(a => $"{a.Key}: {a.Value.GetRawText()}"))})";

    /// <summary>Why this call doesn't fit the pattern, or <c>null</c> when it does.</summary>
    public string? Mismatch(CallExpectation expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (!Tool.Equals(expected.Tool, StringComparison.Ordinal))
        {
            return $"tool {Tool}";
        }

        foreach (var (name, json) in expected.Args ?? new Dictionary<string, JsonElement>())
        {
            var actual = Args.TryGetValue(name, out var value) ? value : (JsonElement?)null;
            if (ArgExpectation.Parse(json).Mismatch(actual) is { } reason)
            {
                return $"{name} {reason}";
            }
        }

        return null;
    }
}
