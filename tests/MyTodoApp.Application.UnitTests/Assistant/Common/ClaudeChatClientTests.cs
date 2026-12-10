using System.Net;
using System.Text;
using Anthropic.Exceptions;
using Azure.Core;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

/// <summary>
/// The real Anthropic SDK against a fake HTTP server in memory: no network, no Azure, no cost. The answers are shaped
/// like the API's own (an error body, or a stream of server-sent events).
/// </summary>
public sealed class ClaudeChatClientTests
{
    private const string Overloaded = """{"type":"error","error":{"type":"overloaded_error","message":"Secret: Add milk"}}""";

    private static readonly string Answer = string.Concat(
        Event("message_start", """{"type":"message_start","message":{"id":"m1","type":"message","role":"assistant","model":"claude","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":12,"output_tokens":1}}}"""),
        Event("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}"""),
        Event("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hello"}}"""),
        Event("content_block_stop", """{"type":"content_block_stop","index":0}"""),
        Event("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":5}}"""),
        Event("message_stop", """{"type":"message_stop"}"""));

    private readonly CapturingLogger<ClaudeChatClient> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stream_Answer_PassesTheTextAndOneUsageReportOn()
    {
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", Answer);

        var updates = await StreamAsync(server);

        Assert.Equal("Hello", string.Concat(updates.Select(u => u.Text)));
        var usage = Assert.Single(updates.SelectMany(u => u.Contents).OfType<UsageContent>());
        Assert.Equal(12, usage.Details.InputTokenCount);
        Assert.Equal(5, usage.Details.OutputTokenCount);
    }

    [Fact]
    public async Task Stream_AnyCall_GoesToTheResourceWithAnAzureTokenAndNoKey()
    {
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", Answer);

        await StreamAsync(server);

        var request = Assert.Single(server.Requests);
        Assert.Equal(new Uri("https://mytodoapp-ai.services.ai.azure.com/anthropic/v1/messages"), request.RequestUri);
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme, ignoreCase: true);
        Assert.Equal("fake-azure-token", request.Headers.Authorization?.Parameter);
        Assert.False(request.Headers.Contains("x-api-key"));
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(529)]
    public async Task Stream_BusyBeforeAnyOutput_ThrowsBusyAndLogsOnlyTheStatus(int status)
    {
        var server = new FakeServer((HttpStatusCode)status, "application/json", Overloaded);

        var exception = await Assert.ThrowsAsync<AssistantBusyException>(() => StreamAsync(server));

        Assert.IsType<AnthropicApiException>(exception.InnerException, exactMatch: false);
        Assert.Single(server.Requests);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(status, entry.Property("StatusCode"));
        Assert.DoesNotContain("Secret", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stream_OverloadedAsTheFirstEvent_ThrowsBusy()
    {
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", Event("error", Overloaded));

        await Assert.ThrowsAsync<AssistantBusyException>(() => StreamAsync(server));
    }

    [Fact]
    public async Task Stream_OverloadedAfterTheEmptyStartEvents_ThrowsBusy()
    {
        // The stream has started (empty updates), but nothing was said yet: still busy.
        var start = Answer[..Answer.IndexOf("event: content_block_delta", StringComparison.Ordinal)];
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", start + Event("error", Overloaded));

        await Assert.ThrowsAsync<AssistantBusyException>(() => StreamAsync(server));
    }

    [Fact]
    public async Task Stream_RateLimitedAsTheFirstEvent_ThrowsBusy()
    {
        var rateLimited = """{"type":"error","error":{"type":"rate_limit_error","message":"Secret: Add milk"}}""";
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", Event("error", rateLimited));

        await Assert.ThrowsAsync<AssistantBusyException>(() => StreamAsync(server));
    }

    [Fact]
    public async Task Stream_OverloadedAfterAToolCall_IsNotBusy()
    {
        var toolCall = string.Concat(
            Event("message_start", """{"type":"message_start","message":{"id":"m1","type":"message","role":"assistant","model":"claude","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":12,"output_tokens":1}}}"""),
            Event("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"call-1","name":"get_lists","input":{}}}"""),
            Event("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{}"}}"""),
            Event("content_block_stop", """{"type":"content_block_stop","index":0}"""));
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", toolCall + Event("error", Overloaded));

        await Assert.ThrowsAsync<AnthropicSseException>(() => StreamAsync(server));
    }

    [Fact]
    public async Task Stream_OverloadedAfterSomeText_IsNotBusy()
    {
        var cut = Answer[..Answer.IndexOf("event: content_block_stop", StringComparison.Ordinal)];
        var server = new FakeServer(HttpStatusCode.OK, "text/event-stream", cut + Event("error", Overloaded));

        await Assert.ThrowsAsync<AnthropicSseException>(() => StreamAsync(server));
    }

    [Fact]
    public async Task Stream_ServerError_IsNotBusyAndLogsTypeAndStatusOnly()
    {
        var body = """{"type":"error","error":{"type":"api_error","message":"Secret: Add milk"}}""";
        var server = new FakeServer(HttpStatusCode.InternalServerError, "application/json", body);

        await Assert.ThrowsAsync<Anthropic5xxException>(() => StreamAsync(server));

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(500, entry.Property("StatusCode"));
        Assert.DoesNotContain("Secret", entry.Message, StringComparison.Ordinal);
    }

    private static string Event(string name, string data) => $"event: {name}\ndata: {data}\n\n";

    private async Task<List<ChatResponseUpdate>> StreamAsync(FakeServer server)
    {
        var options = new ClaudeOptions { ResourceName = "mytodoapp-ai", Model = "claude" };
        using var http = new HttpClient(server);
        using var claude = ClaudeChatClient.Create(options, new FakeAzureToken(), http, _logger);

        List<ChatResponseUpdate> updates = [];
        await foreach (var update in claude.GetStreamingResponseAsync(
                           [new(ChatRole.User, "Secret: Add milk")], new ChatOptions { MaxOutputTokens = 100 }, Ct))
        {
            updates.Add(update);
        }

        return updates;
    }

    /// <summary>Azure's sign-in without Azure: always the same token.</summary>
    private sealed class FakeAzureToken : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("fake-azure-token", DateTimeOffset.MaxValue);

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new(GetToken(requestContext, cancellationToken));
    }

    /// <summary>Answers every request with the same response, and remembers the requests.</summary>
    private sealed class FakeServer(HttpStatusCode status, string contentType, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType),
            });
        }
    }
}
