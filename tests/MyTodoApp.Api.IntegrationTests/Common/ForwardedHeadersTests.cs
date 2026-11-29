using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Forwarded headers (SPEC 10.2): client IP from <c>X-Forwarded-For</c> (at most <c>ForwardLimit</c> hops from the
/// right, default 3, and only through trusted private proxies) and scheme from <c>X-Forwarded-Proto</c>.
/// On Azure the API sees <c>client, external ingress, nginx</c>; ingress and nginx use <c>100.100.0.0/16</c>.
/// The test server has no connection IP, so the rightmost entry stands in for the proxy that connected.
/// </summary>
public sealed class ForwardedHeadersTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string ConnectionPath = TestEndpoints.Prefix + "/connection";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("203.0.113.5", "203.0.113.5")]
    [InlineData("203.0.113.5, 100.100.0.92, 100.100.0.40", "203.0.113.5")]
    [InlineData("203.0.113.5, 100.100.0.92", "203.0.113.5")]
    [InlineData("203.0.113.5, ::ffff:100.100.0.92, ::ffff:100.100.0.40", "203.0.113.5")]
    [InlineData("2001:db8::5, 100.100.0.92, 100.100.0.40", "2001:db8::5")]
    public async Task Request_WithXForwardedFor_DefaultLimitUsesClientIpBehindTrustedProxies(string forwardedFor, string expectedIp)
    {
        using var client = factory.CreateClient();

        var connection = await GetConnectionAsync(client, forwardedFor, "https");

        Assert.Equal(expectedIp, connection.RemoteIp);
        Assert.Equal("https", connection.Scheme);
    }

    [Theory]
    [InlineData("192.0.2.66, 203.0.113.5, 100.100.0.92, 100.100.0.40")]
    [InlineData("10.1.2.3, 203.0.113.5, 100.100.0.92, 100.100.0.40")]
    [InlineData("192.0.2.66, 10.1.2.3, 203.0.113.5, 100.100.0.92")]
    [InlineData("192.0.2.66, 203.0.113.5")]
    public async Task Request_WithSpoofedLeadingXForwardedFor_StopsAtFirstPublicAddress(string forwardedFor)
    {
        using var client = factory.CreateClient();

        var connection = await GetConnectionAsync(client, forwardedFor, "https");

        Assert.Equal("203.0.113.5", connection.RemoteIp);
    }

    [Fact]
    public async Task Request_MoreTrustedHopsThanTheLimit_StopsAtTheLimit()
    {
        using var client = factory.CreateClient();

        var connection = await GetConnectionAsync(client, "203.0.113.5, 10.0.0.9, 100.100.0.1, 100.100.0.92, 100.100.0.40", "https");

        Assert.Equal("100.100.0.1", connection.RemoteIp);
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
