using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

public static class AssistantChatClientBuilderExtensions
{
    /// <summary>
    /// Adds the budget client (SPEC 11.2 layer 2). Call it after <c>UseFunctionInvocation()</c>, so it sits under the
    /// tool loop and sees every model call. Needs <see cref="IAssistantBudget"/> and <see cref="AssistantOptions"/>
    /// from the provider passed to <c>Build</c>.
    /// </summary>
    public static ChatClientBuilder UseAssistantBudget(this ChatClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use((inner, services) => new BudgetChatClient(
            inner,
            services.GetRequiredService<IAssistantBudget>(),
            AssistantCost.From(services.GetRequiredService<IOptions<AssistantOptions>>().Value)));
    }
}
