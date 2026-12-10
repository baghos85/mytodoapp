using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// Access from configuration (SPEC 11.11): everyone with the fake model (Development only); otherwise only the users in
/// <see cref="AssistantOptions.AllowedUsers"/>, and only while Claude is configured. The same limits for every user.
/// </summary>
internal sealed class AssistantAccess(IOptions<AssistantOptions> options, IOptions<ClaudeOptions> claude)
    : IAssistantAccess
{
    public bool IsAllowed(Guid userId) =>
        options.Value.UseFakeModel
        || (claude.Value.IsConfigured && options.Value.AllowedUsers.Contains(userId));

    public AssistantLimits LimitsFor(Guid userId) =>
        new(NanoUsd.FromUsd(options.Value.UserMonthlyLimitUsd), NanoUsd.FromUsd(options.Value.AppMonthlyLimitUsd));
}
