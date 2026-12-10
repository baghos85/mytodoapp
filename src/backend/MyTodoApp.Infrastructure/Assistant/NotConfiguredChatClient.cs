using Microsoft.Extensions.AI;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The model until Claude is configured (SPEC 11.2): it can be created, so the API starts, but every call throws. Nobody
/// is allowed by default, so it is only called if someone was allowed without a model; that turn then fails and keeps
/// its reservation, like any failed call.
/// </summary>
internal sealed class NotConfiguredChatClient : IChatClient
{
    private const string Message = "The assistant's model is not configured.";

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(Message);

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(Message);

    // The usual convention: a caller asking for this type (and no key) gets this object.
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }
}
