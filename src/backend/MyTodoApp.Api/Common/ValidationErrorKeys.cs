using System.Text.Json;

namespace MyTodoApp.Api.Common;

/// <summary>
/// camelCase keys for <c>ValidationProblemDetails.errors</c> (SPEC 4.1: <c>errors.password</c>, not
/// <c>errors.Password</c>). The built-in Minimal API validation (<c>AddValidation()</c>) keys errors by the C# property
/// name and ignores the JSON naming policy and <c>[JsonPropertyName]</c>; its result is written outside endpoint
/// filters, so the keys are rewritten in <c>CustomizeProblemDetails</c> for every validation problem.
/// Endpoints marked with <see cref="KeepKeysMetadata"/> are left alone: the Identity endpoints, whose keys are
/// Identity error codes (<c>DuplicateUserName</c>, <c>PasswordTooShort</c>...) per SPEC 4.4.
/// </summary>
public static class ValidationErrorKeys
{
    public static void ToCamelCase(ProblemDetailsContext context)
    {
        if (context.ProblemDetails is not HttpValidationProblemDetails problem
            || context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<KeepKeysMetadata>() is not null)
        {
            return;
        }

        var errors = problem.Errors.ToList();
        problem.Errors.Clear();
        foreach (var (key, messages) in errors)
        {
            var camelKey = ToCamelCasePath(key);
            problem.Errors[camelKey] = problem.Errors.TryGetValue(camelKey, out var existing)
                ? [.. existing, .. messages]
                : messages;
        }
    }

    // "Items[0].DueDate" -> "items[0].dueDate"
    private static string ToCamelCasePath(string key) =>
        string.Join('.', key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));

    /// <summary>Endpoint metadata: keep this endpoint's validation error keys as they are.</summary>
    public sealed class KeepKeysMetadata
    {
        public static readonly KeepKeysMetadata Instance = new();
    }
}
