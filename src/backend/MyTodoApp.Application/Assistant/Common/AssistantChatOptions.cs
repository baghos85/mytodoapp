using Microsoft.Extensions.AI;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// What every model call of a turn carries besides the conversation: whose budget it uses (SPEC 11.9). The engine sets
/// it once in the turn's <see cref="ChatOptions"/>; the budget client reads it and removes it before the model, so the
/// user id is never sent to the provider (SPEC 11.12).
/// </summary>
public static class AssistantChatOptions
{
    public const string UserIdKey = "mytodoapp.userId";

    public static void SetUserId(ChatOptions options, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AdditionalProperties ??= new AdditionalPropertiesDictionary();
        options.AdditionalProperties[UserIdKey] = userId;
    }

    /// <exception cref="InvalidOperationException">No user id was set: a call without a budget is never made.</exception>
    public static Guid GetUserId(ChatOptions? options) =>
        options?.AdditionalProperties?.TryGetValue(UserIdKey, out var value) == true && value is Guid userId
            ? userId
            : throw new InvalidOperationException("A model call needs the user id, or no budget can be charged.");

    /// <summary>A copy for the model: the same options without the user id. The turn's options stay unchanged.</summary>
    public static ChatOptions WithoutUserId(ChatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var copy = options.Clone();
        copy.AdditionalProperties?.Remove(UserIdKey);
        return copy;
    }
}
