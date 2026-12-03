using System.Globalization;
using MyTodoApp.Application.Common.Time;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The system prompt (SPEC 11.8): the fixed instructions, plus today's date in the user's time zone.</summary>
public static class AssistantSystemPrompt
{
    private const string ResourceName = "assistant-system.md";

    /// <summary>The fixed instructions, read once from the embedded file.</summary>
    public static string Instructions { get; } = Load();

    /// <summary>The prompt for one turn. Never contains the user's email or id.</summary>
    public static string Create(TimeProvider timeProvider, string? timeZone)
    {
        var today = timeProvider.GetToday(UserTimeZone.Resolve(timeZone));
        var date = today.ToString("dddd, yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{Instructions}\n\nToday is {date} (time zone {timeZone}).";
    }

    private static string Load()
    {
        using var stream = typeof(AssistantSystemPrompt).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded file {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    }
}
