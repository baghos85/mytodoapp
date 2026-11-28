using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Forwarded headers (SPEC 10.2): client IP from <c>X-Forwarded-For</c> (at most <c>ForwardLimit</c> hops from the
/// right, default 2) and scheme from <c>X-Forwarded-Proto</c>.
/// </summary>
public sealed class ForwardedHeadersTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string ConnectionPath = TestEndpoints.Prefix + "/connection";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("203.0.113.5", "203.0.113.5")]
    [InlineData("198.51.100.7, 203.0.113.5", "198.51.100.7")]
    // A client-supplied (spoofed) leftmost entry beyond the 2 trusted hops is ignored.
    [InlineData("192.0.2.66, 198.51.100.7, 203.0.113.5", "198.51.100.7")]
    public async Task Request_WithXForwardedFor_DefaultLimitUsesAtMostTwoHops(string forwardedFor, string expectedIp)
    {
        using var client = factory.CreateClient();

        var connection = await GetConnectionAsync(client, forwardedFor, "https");

        Assert.Equal(expectedIp, connection.RemoteIp);
        Assert.Equal("https", connection.Scheme);
    }

    [Fact]
    public async Task Request_ForwardLimitConfiguredToOne_UsesOnlyTheLastHop()
    {
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ForwardedHeaders:ForwardLimit", "1"));
        using var client = host.CreateClient();

        var connection = await GetConnectionAsync(client, "198.51.100.7, 203.0.113.5", "https");

        Assert.Equal("203.0.113.5", connection.RemoteIp);
    }

    [Fact]
    public async Task Startup_ForwardLimitZero_Fails()
    {
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ForwardedHeaders:ForwardLimit", "0"));

        Assert.ThrowsAny<Exception>(() => host.CreateClient());
    }

    private static async Task<TestEndpoints.ConnectionDto> GetConnectionAsync(
        HttpClient client, string forwardedFor, string forwardedProto)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ConnectionPath);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        using var response = await client.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TestEndpoints.ConnectionDto>(Ct))!;
    }
}
