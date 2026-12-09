using System.ComponentModel.DataAnnotations;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// Settings under <c>Assistant:</c> (SPEC 11.11), checked when the API starts. The three Claude settings come with
/// the Claude client (6a) as <c>ClaudeOptions</c>.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>User ids allowed to use the assistant (<c>Assistant:AllowedUsers:0</c>, ...). Empty: nobody.</summary>
    public IList<Guid> AllowedUsers { get; } = [];

    /// <summary>One limit for every user, per UTC month. <c>2</c> only while the owner is the only allowed user.</summary>
    [Range(typeof(decimal), "0", "1000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal UserMonthlyLimitUsd { get; set; } = 2m;

    /// <summary>The limit for all users together, per UTC month.</summary>
    [Range(typeof(decimal), "0", "1000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal AppMonthlyLimitUsd { get; set; } = 10m;

    [Range(0.000001, 1000)]
    public decimal InputUsdPerMillionTokens { get; set; } = 0.10m;

    [Range(0.000001, 1000)]
    public decimal OutputUsdPerMillionTokens { get; set; } = 0.50m;

    /// <summary>The time limit of one turn (SPEC 11.7); tests set it to <c>0</c>.</summary>
    [Range(0, 120)]
    public int TurnTimeoutSeconds { get; set; } = 60;

    /// <summary>Development only: a scripted model instead of Claude, and every user is allowed (compose, E2E).</summary>
    public bool UseFakeModel { get; set; }
}
