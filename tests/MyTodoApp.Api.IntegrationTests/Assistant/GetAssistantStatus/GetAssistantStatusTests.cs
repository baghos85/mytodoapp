using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MyTodoApp.Api.IntegrationTests.Assistant.Common;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Assistant.GetAssistantStatus;

/// <summary>
/// Endpoint 25, <c>GET /api/v1/assistant/status</c> (SPEC 11.4). The base factory allows nobody; allowed users get a
/// host with <c>Assistant:AllowedUsers:0</c> set to their id and Claude configured, because without a resource nobody is
/// allowed (SPEC 11.11). Nothing calls Claude here. Default limits: the user $2, the app $10.
/// </summary>
public sealed class GetAssistantStatusTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateTimeOffset MidDecember = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetStatus_NotAllowed_ReturnsNotAvailable()
    {
        factory.Time.UtcNow = MidDecember;
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        var status = await client.Http.GetStatusOkAsync();

        Assert.Equal(["available", "usedPercent", "limitReached", "resetsAt"], status.EnumerateObject().Select(p => p.Name));
        Assert.False(status.GetProperty("available").GetBoolean());
        Assert.Equal(0, status.GetProperty("usedPercent").GetInt32());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("limitReached").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("resetsAt").ValueKind);
    }

    [Fact]
    public async Task GetStatus_Allowed_ReturnsThePercentOfTheAllowanceAndTheNextReset()
    {
        await using var session = await SignInAllowedAsync();
        // $0.25 of $2 is 12.5 %, rounded down.
        await AssistantApi.SetUserUsageAsync(factory, session.UserId, MidDecember, 250_000_000);

        var status = await session.Client.Http.GetStatusOkAsync();

        Assert.Equal(["available", "usedPercent", "limitReached", "resetsAt"], status.EnumerateObject().Select(p => p.Name));
        Assert.True(status.GetProperty("available").GetBoolean());
        Assert.Equal(12, status.GetProperty("usedPercent").GetInt32());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("limitReached").ValueKind);
        Assert.Equal("2027-01-01T00:00:00Z", status.GetProperty("resetsAt").GetString());
    }

    [Fact]
    public async Task GetStatus_AllowanceUsedUp_Returns100AndUserLimit()
    {
        await using var session = await SignInAllowedAsync();
        await AssistantApi.SetUserUsageAsync(factory, session.UserId, MidDecember, 2_000_000_000);

        var status = await session.Client.Http.GetStatusOkAsync();

        Assert.Equal(100, status.GetProperty("usedPercent").GetInt32());
        Assert.Equal("user", status.GetProperty("limitReached").GetString());
    }

    [Fact]
    public async Task GetStatus_AnotherAllowedUsersUsage_DoesNotCountForMe()
    {
        await using var session = await SignInAllowedAsync();
        using var other = factory.CreateCookieClient();
        var otherUser = await other.RegisterAndLoginAsync(factory);
        await AssistantApi.SetUserUsageAsync(factory, otherUser.Id, MidDecember, 2_000_000_000);

        var status = await session.Client.Http.GetStatusOkAsync();

        Assert.Equal(0, status.GetProperty("usedPercent").GetInt32());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("limitReached").ValueKind);
    }

    [Fact]
    public async Task GetStatus_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.GetStatusAsync();

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    // Registers a user, then signs them in on a host of the same database that allows exactly that user.
    private async Task<AllowedSession> SignInAllowedAsync()
    {
        factory.Time.UtcNow = MidDecember;
        using var registering = factory.CreateCookieClient();
        var user = await registering.RegisterAndLoginAsync(factory);

        var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Assistant:AllowedUsers:0", user.Id.ToString())
            .UseSetting("Assistant:ResourceName", "mytodoapp-ai")
            .UseSetting("Assistant:Model", "claude"));
        var client = host.CreateCookieClient(factory.Time);
        using (var login = await client.Http.LoginAsync(user.Email))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        return new AllowedSession(host, client, user.Id);
    }

    private sealed class AllowedSession(WebApplicationFactory<Program> host, CookieClient client, Guid userId)
        : IAsyncDisposable
    {
        public CookieClient Client { get; } = client;

        public Guid UserId { get; } = userId;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await host.DisposeAsync();
        }
    }
}
