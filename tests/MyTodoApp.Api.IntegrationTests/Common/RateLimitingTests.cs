using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Auth rate limit (SPEC 5.6, ADR-011): register, login and <c>DELETE /auth/me</c> share a fixed window per client IP;
/// the request over the limit is <c>429</c> ProblemDetails with <c>Retry-After</c>. Each test builds its own host
/// (fresh limiter) with a low limit and a long window, so the window can't reset during the test.
/// </summary>
public sealed class RateLimitingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> LimitedEndpoints => new() { "register", "login", "deleteMe" };

    [Theory]
    [MemberData(nameof(LimitedEndpoints))]
    public async Task LimitedEndpoint_OverTheLimit_Returns429ProblemDetailsWithRetryAfter(string endpoint)
    {
        await using var host = CreateHost(permitLimit: 2);
        using var client = host.CreateCookieClient(factory.Time);

        using (var first = await SendAsync(client, endpoint))
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, first.StatusCode);
        }

        using (var second = await SendAsync(client, endpoint))
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, second.StatusCode);
        }

        using var third = await SendAsync(client, endpoint);

        var problem = await AuthApi.ReadProblemAsync(third, HttpStatusCode.TooManyRequests);
        Assert.Equal("Too Many Requests", problem.GetProperty("title").GetString());
        Assert.Equal("https://tools.ietf.org/html/rfc6585#section-4", problem.GetProperty("type").GetString());
        var retryAfter = Assert.Single(third.Headers.GetValues("Retry-After"));
        Assert.InRange(int.Parse(retryAfter, System.Globalization.CultureInfo.InvariantCulture), 1, 3600);
    }

    [Fact]
    public async Task LimitedEndpoints_SameClient_ShareOneWindow()
    {
        await using var host = CreateHost(permitLimit: 2);
        using var client = host.CreateCookieClient(factory.Time);

        using var register = await SendAsync(client, "register");
        using var login = await SendAsync(client, "login");
        using var deleteMe = await SendAsync(client, "deleteMe");

        Assert.NotEqual(HttpStatusCode.TooManyRequests, register.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, login.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, deleteMe.StatusCode);
    }

    [Fact]
    public async Task UnlimitedEndpoints_ManyRequests_AreNotRateLimited()
    {
        await using var host = CreateHost(permitLimit: 1);
        using var client = host.CreateCookieClient(factory.Time);

        for (var i = 0; i < 3; i++)
        {
            using var me = await client.Http.GetAsync(AuthApi.MePath, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
            using var logout = await client.Http.PostAsync(AuthApi.LogoutPath, content: null, Ct);
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }
    }

    [Fact]
    public async Task LimitedEndpoint_DifferentForwardedClientIps_HaveSeparateWindows()
    {
        await using var host = CreateHost(permitLimit: 1);
        using var client = host.CreateCookieClient(factory.Time);

        using var first = await SendFromAsync(client, "203.0.113.10");
        using var otherClient = await SendFromAsync(client, "203.0.113.11");
        using var firstAgain = await SendFromAsync(client, "203.0.113.10");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, otherClient.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, firstAgain.StatusCode);
    }

    [Fact]
    public async Task LimitedEndpoint_SpoofedLeadingForwardedEntries_StaySameWindow()
    {
        await using var host = CreateHost(permitLimit: 1);
        using var client = host.CreateCookieClient(factory.Time);

        // As on Azure: client, external ingress, nginx. The client rotates its own (spoofed) leading entries.
        using var first = await SendFromAsync(client, "192.0.2.1, 203.0.113.30, 100.100.0.92, 100.100.0.40");
        using var spoofedPublic = await SendFromAsync(client, "192.0.2.2, 203.0.113.30, 100.100.0.92, 100.100.0.40");
        using var spoofedPrivate = await SendFromAsync(client, "10.9.9.9, 203.0.113.30, 100.100.0.92, 100.100.0.40");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, spoofedPublic.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, spoofedPrivate.StatusCode);
    }

    [Fact]
    public async Task LimitedEndpoint_DifferentClientsBehindTheSameProxies_HaveSeparateWindows()
    {
        await using var host = CreateHost(permitLimit: 1);
        using var client = host.CreateCookieClient(factory.Time);

        using var first = await SendFromAsync(client, "203.0.113.40, 100.100.0.92, 100.100.0.40");
        using var otherClient = await SendFromAsync(client, "203.0.113.41, 100.100.0.92, 100.100.0.40");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, otherClient.StatusCode);
    }

    [Fact]
    public async Task LimitedEndpoint_Rejected_LogsWarningWithoutClientIp()
    {
        var logs = new CapturingLoggerProvider();
        await using var host = CreateHost(permitLimit: 1, logs);
        using var client = host.CreateCookieClient(factory.Time);

        using var first = await SendFromAsync(client, "203.0.113.20");
        using var rejected = await SendFromAsync(client, "203.0.113.20");

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        var entry = Assert.Single(logs.Entries, e => e.OriginalFormat == "Rate limit exceeded for {RequestMethod} {RequestPath}");
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains("203.0.113.20", StringComparison.Ordinal));
    }

    private WebApplicationFactory<Program> CreateHost(int permitLimit, CapturingLoggerProvider? logs = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Auth:PermitLimit", permitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("RateLimiting:Auth:Window", "01:00:00");
            if (logs is not null)
            {
                builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs));
            }
        });

    private static Task<HttpResponseMessage> SendAsync(CookieClient client, string endpoint) => endpoint switch
    {
        "register" => client.Http.RegisterAsync(AuthApi.NewEmail()),
        "login" => client.Http.LoginAsync(AuthApi.NewEmail()),
        "deleteMe" => client.Http.DeleteMeWithPasswordAsync(AuthApi.Password),
        _ => throw new ArgumentOutOfRangeException(nameof(endpoint)),
    };

    private static Task<HttpResponseMessage> SendFromAsync(CookieClient client, string clientIp)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, AuthApi.RegisterPath)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { email = AuthApi.NewEmail(), password = AuthApi.Password }),
        };
        request.Headers.Add("X-Forwarded-For", clientIp);
        return client.Http.SendAsync(request, Ct);
    }
}
