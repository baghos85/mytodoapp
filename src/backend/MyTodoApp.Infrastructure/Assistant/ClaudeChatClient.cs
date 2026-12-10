using System.Runtime.CompilerServices;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Foundry;
using Anthropic.Models;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// Layer 3 of the pipeline with Claude, through Microsoft Foundry on Azure (SPEC 11.2, ADR-032). There is no key: the
/// API signs in with its managed identity, or in Development with the developer's Azure CLI sign-in. Creating it
/// makes no call; the first call asks Azure for a token. Its one job besides passing calls on: a busy provider before
/// any output becomes <see cref="AssistantBusyException"/>, so the budget refunds and the user is told to try again.
/// </summary>
internal sealed partial class ClaudeChatClient(IChatClient claude, ILogger<ClaudeChatClient> logger)
    : DelegatingChatClient(claude)
{
    // HTTP 529 is Anthropic's "overloaded"; it counts like 503 (SPEC 11.2).
    private const int Overloaded = 529;

    public static ClaudeChatClient Create(
        ClaudeOptions options, IHostEnvironment environment, ILogger<ClaudeChatClient> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        return Create(options, CredentialFor(options, environment), httpClient: null, logger);
    }

    /// <summary>For tests: any credential, and an <see cref="HttpClient"/> that never leaves the process.</summary>
    internal static ClaudeChatClient Create(
        ClaudeOptions options, TokenCredential credential, HttpClient? httpClient, ILogger<ClaudeChatClient> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        var credentials = new AnthropicFoundryIdentityTokenCredentials(credential, options.ResourceName!);

        // MaxRetries 0: one reservation = one HTTP request (SPEC 11.9), the SDK must not retry on its own.
        // OpenTelemetry off: no spans, which could hold the conversation (SPEC 11.12).
        var client = httpClient is null
            ? new AnthropicFoundryClient(credentials) { MaxRetries = 0, OpenTelemetry = false }
            : new AnthropicFoundryClient(credentials) { MaxRetries = 0, OpenTelemetry = false, HttpClient = httpClient };

        return new ClaudeChatClient(client.AsIChatClient(options.Model), logger);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var updates = base.GetStreamingResponseAsync(messages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        // A stream starts with a few empty updates: "output" is the first text or tool call.
        var anyOutput = false;
        while (true)
        {
            // C# allows no "yield return" inside a try that has a catch, so only the wait is in the try.
            bool hasUpdate;
            try
            {
                hasUpdate = await updates.MoveNextAsync();
            }
            catch (AnthropicException exception) when (!anyOutput && IsBusy(exception))
            {
                LogBusy(StatusOf(exception));
                throw new AssistantBusyException(exception);
            }
            catch (AnthropicException exception)
            {
                // Type and status only: the provider's message may quote the request (SPEC 11.12).
                LogFailed(exception.GetType().Name, StatusOf(exception));
                throw;
            }

            if (!hasUpdate)
            {
                yield break;
            }

            anyOutput |= updates.Current.Contents.Any(
                content => content is TextContent { Text.Length: > 0 } or FunctionCallContent);
            yield return updates.Current;
        }
    }

    // Who the API is: its managed identity in Azure; in Development, whoever is signed in with "az login".
    private static TokenCredential CredentialFor(ClaudeOptions options, IHostEnvironment environment) =>
        environment.IsDevelopment()
            ? new AzureCliCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(options.ManagedIdentityClientId!));

    // 429, 503 and 529 as an HTTP answer, or "overloaded" / "rate limited" as the stream's first event.
    private static bool IsBusy(AnthropicException exception) => exception switch
    {
        AnthropicApiException api => (int)api.StatusCode is 429 or 503 or Overloaded,
        AnthropicSseException sse => sse.ErrorType is ErrorType.OverloadedError or ErrorType.RateLimitError,
        _ => false,
    };

    private static int? StatusOf(AnthropicException exception) =>
        exception is AnthropicApiException api ? (int)api.StatusCode : null;

    [LoggerMessage(Level = LogLevel.Information, Message = "Claude was busy (status {StatusCode})")]
    private partial void LogBusy(int? statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude call failed with {ExceptionType} (status {StatusCode})")]
    private partial void LogFailed(string exceptionType, int? statusCode);
}
