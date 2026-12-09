using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// Access from configuration: the users in <see cref="AssistantOptions.AllowedUsers"/>, or everyone with the fake model
/// (Development only). The same limits for every user. 6a adds: without a Claude resource nobody is allowed.
/// </summary>
internal sealed class AssistantAccess(IOptions<AssistantOptions> options) : IAssistantAccess
{
    public bool IsAllowed(Guid userId) =>
        options.Value.UseFakeModel || options.Value.AllowedUsers.Contains(userId);

    public AssistantLimits LimitsFor(Guid userId) =>
        new(NanoUsd.FromUsd(options.Value.UserMonthlyLimitUsd), NanoUsd.FromUsd(options.Value.AppMonthlyLimitUsd));
}
