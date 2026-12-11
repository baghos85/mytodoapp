using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyTodoApp.Api.IntegrationTests.Assistant.Common;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Assistant.SendMessage;

/// <summary>
/// The per-user rate limit of endpoint 22 (SPEC 11.4, 11.10): over the limit, <c>429</c> ProblemDetails with
/// <c>code: "rateLimit"</c> and <c>Retry-After</c>, before the handler (no turn stored); other users and the other
/// assistant endpoints are not affected; the next window allows sends again. Each test builds its own host (fresh
/// limiter) with the scripted model and a low limit; windows follow the factory's clock, so nothing waits.
/// </summary>
public sealed class SendMessageRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // 20 seconds into a one-minute window.
    private static readonly DateTimeOffset Now = new(2030, 6, 15, 10, 0, 20, TimeSpan.Zero);

    [Fact]
    public async Task SendMessage_UnderTheLimit_IsAnswered()
    {
        factory.Time.UtcNow = Now;
        await using var host = CreateHost(permitLimit: 2);
        var (client, user) = await SignInAsync(host);
        using var _ = client;

        await SendAndExpectDoneAsync(client.Http);
        await SendAndExpectDoneAsync(client.Http);

        Assert.Equal(2, (await AssistantApi.TurnIdsOfAsync(host, user.Id)).Count);
    }

    [Fact]
    public async Task SendMessage_OverTheLimit_Returns429RateLimitWithRetryAfterAndStoresNoTurn()
    {
        factory.Time.UtcNow = Now;
        await using var host = CreateHost(permitLimit: 1);
        var (client, user) = await SignInAsync(host);
        using var _ = client;
        await SendAndExpectDoneAsync(client.Http);

        using var limited = await client.Http.SendMessageAsync("Hi");

        var problem = await AuthApi.ReadProblemAsync(limited, HttpStatusCode.TooManyRequests);
        Assert.Equal("Too Many Requests", problem.GetProperty("title").GetString());
        Assert.Equal("https://tools.ietf.org/html/rfc6585#section-4", problem.GetProperty("type").GetString());
        Assert.Equal("Too many requests. Try again later.", problem.GetProperty("detail").GetString());
        Assert.Equal("rateLimit", problem.GetProperty("code").GetString());
        Assert.Equal("40", Assert.Single(limited.Headers.GetValues("Retry-After")));
        Assert.Single(await AssistantApi.TurnIdsOfAsync(host, user.Id));
    }

    [Fact]
    public async Task SendMessage_OverTheLimit_LogsWarningWithoutTheUser()
    {
        factory.Time.UtcNow = Now;
        var logs = new CapturingLoggerProvider();
        await using var host = CreateHost(permitLimit: 1, logs);
        var (client, user) = await SignInAsync(host);
        using var _ = client;
        await SendAndExpectDoneAsync(client.Http);

        using var limited = await client.Http.SendMessageAsync("Hi");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var entry = Assert.Single(logs.Entries, e => e.OriginalFormat == "Rate limit exceeded for {RequestMethod} {RequestPath}");
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal($"Rate limit exceeded for POST {AssistantApi.MessagesPath}", entry.Message);
        Assert.DoesNotContain(
            logs.Entries, e => e.Message.Contains(user.Id.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SendMessage_OtherUserOverTheLimit_DoesNotAffectThisUser()
    {
        factory.Time.UtcNow = Now;
        await using var host = CreateHost(permitLimit: 1);
        using var limitedClient = (await SignInAsync(host)).Client;
        using var client = (await SignInAsync(host)).Client;
        await SendAndExpectDoneAsync(limitedClient.Http);
        using (var limited = await limitedClient.Http.SendMessageAsync("Hi"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        }

        await SendAndExpectDoneAsync(client.Http);
    }

    [Fact]
    public async Task SendMessage_NextWindow_IsAnsweredAgain()
    {
        factory.Time.UtcNow = Now;
        await using var host = CreateHost(permitLimit: 1);
        var (client, user) = await SignInAsync(host);
        using var _ = client;
        await SendAndExpectDoneAsync(client.Http);
        using (var limited = await client.Http.SendMessageAsync("Hi"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        }

        factory.Time.Advance(TimeSpan.FromSeconds(40));

        await SendAndExpectDoneAsync(client.Http);
        Assert.Equal(2, (await AssistantApi.TurnIdsOfAsync(host, user.Id)).Count);
    }

    [Fact]
    public async Task OtherAssistantEndpoints_AfterTheLimitIsReached_AreNotRateLimited()
    {
        factory.Time.UtcNow = Now;
        await using var host = CreateHost(permitLimit: 1);
        using var client = (await SignInAsync(host)).Client;
        await SendAndExpectDoneAsync(client.Http);

        for (var i = 0; i < 3; i++)
        {
            Assert.Single(await client.Http.GetTurnsOkAsync());
            await client.Http.GetStatusOkAsync();
        }
    }

    private WebApplicationFactory<Program> CreateHost(int permitLimit, CapturingLoggerProvider? logs = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Assistant:UseFakeModel", "true");
            builder.UseSetting(
                "RateLimiting:Assistant:PermitLimit", permitLimit.ToString(CultureInfo.InvariantCulture));
            if (logs is not null)
            {
                builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs));
            }
        });

    private async Task<(CookieClient Client, TestUser User)> SignInAsync(WebApplicationFactory<Program> host)
    {
        var client = host.CreateCookieClient(factory.Time);
        var user = await client.RegisterAndLoginAsync(host);
        return (client, user);
    }

    private static async Task SendAndExpectDoneAsync(HttpClient client)
    {
        using var response = await client.SendMessageAsync("Hi");
        Assert.Equal("done", AssistantApi.Types(await AssistantApi.ReadEventsAsync(response))[^1]);
    }
}
