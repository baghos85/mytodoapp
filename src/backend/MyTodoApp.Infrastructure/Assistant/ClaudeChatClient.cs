using Anthropic;
using Anthropic.Foundry;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// Layer 3 of the pipeline with Claude, through Microsoft Foundry on Azure (SPEC 11.2, ADR-032). There is no key: the
/// API signs in with its managed identity, or in Development with the developer's Azure CLI sign-in. Creating it
/// makes no call; the first call asks Azure for a token.
/// </summary>
internal sealed class ClaudeChatClient(IChatClient claude) : DelegatingChatClient(claude)
{
    public static ClaudeChatClient Create(ClaudeOptions options, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);

        var credentials = new AnthropicFoundryIdentityTokenCredentials(
            CredentialFor(options, environment), options.ResourceName!);
        var client = new AnthropicFoundryClient(credentials)
        {
            // One reservation = one HTTP request (SPEC 11.9): the SDK must not retry on its own.
            MaxRetries = 0,

            // No spans: depending on the environment, they could hold the conversation (SPEC 11.12).
            OpenTelemetry = false,
        };

        return new ClaudeChatClient(client.AsIChatClient(options.Model));
    }

    // Who the API is: its managed identity in Azure; in Development, whoever is signed in with "az login".
    private static TokenCredential CredentialFor(ClaudeOptions options, IHostEnvironment environment) =>
        environment.IsDevelopment()
            ? new AzureCliCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(options.ManagedIdentityClientId!));
}
