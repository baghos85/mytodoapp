namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// Claude through Microsoft Foundry (SPEC 11.11, ADR-032), in the same <c>Assistant:</c> section as
/// <see cref="Application.Assistant.Common.AssistantOptions"/>. There is no key: the API signs in to Azure with its
/// managed identity, or in Development with the developer's Azure CLI sign-in. Checked when the API starts.
/// </summary>
internal sealed class ClaudeOptions
{
    public const string SectionName = "Assistant";

    /// <summary>The Foundry resource name (the <c>https://&lt;name&gt;.services.ai.azure.com</c> part). Empty: off.</summary>
    public string? ResourceName { get; set; }

    /// <summary>The deployment name of the model; the model version is pinned in Bicep (ADR-032).</summary>
    public string? Model { get; set; }

    /// <summary>The client id of the API's managed identity. Not used in Development (Azure CLI sign-in there).</summary>
    public string? ManagedIdentityClientId { get; set; }

    /// <summary>Whether Claude is configured at all. Without it, nobody may use the assistant (except the fake model).</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ResourceName);
}
