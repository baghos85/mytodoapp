using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace MyTodoApp.Api.Common;

/// <summary>
/// Client IP and scheme from <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> (SPEC 10.2, ADR-009). On Azure a request
/// passes three proxies that each append one entry: external ingress (client IP) -> nginx (external ingress IP) ->
/// internal ingress (nginx IP), so <c>ForwardedHeaders:ForwardLimit</c> defaults to <see cref="DefaultForwardLimit"/>.
/// Only proxies in <see cref="TrustedProxyNetworks"/> (private, Container Apps and loopback ranges) are believed: the
/// middleware stops at the first public address, so a client can't spoof its IP with its own leading entries even if
/// the hop count differs from the limit. The rate limiter partitions on the resulting client IP.
/// <c>UseForwardedHeaders()</c> must be the first middleware (before <c>UseExceptionHandler()</c>).
/// </summary>
public static class ForwardedHeadersSetup
{
    public const string ForwardLimitKey = "ForwardedHeaders:ForwardLimit";
    public const int DefaultForwardLimit = 3;

    /// <summary>
    /// Networks the proxies in front of the API use. Container Apps ingress connects from <c>100.100.0.0/16</c>
    /// (observed on Azure), inside the shared address space <c>100.64.0.0/10</c>; compose uses Docker's private ranges.
    /// </summary>
    public static IReadOnlyList<System.Net.IPNetwork> TrustedProxyNetworks { get; } =
    [
        System.Net.IPNetwork.Parse("10.0.0.0/8"),
        System.Net.IPNetwork.Parse("172.16.0.0/12"),
        System.Net.IPNetwork.Parse("192.168.0.0/16"),
        System.Net.IPNetwork.Parse("100.64.0.0/10"),
        System.Net.IPNetwork.Parse("127.0.0.0/8"),
        System.Net.IPNetwork.Parse("fc00::/7"),
        new System.Net.IPNetwork(IPAddress.IPv6Loopback, 128),
    ];

    public static IServiceCollection AddApiForwardedHeaders(this IServiceCollection services)
    {
        // Never unlimited (null) or 0, and never trust every proxy: a client could spoof its IP with its own
        // X-Forwarded-For entries.
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (var network in TrustedProxyNetworks)
                {
                    options.KnownIPNetworks.Add(network);
                }

                options.ForwardLimit = configuration.GetValue(ForwardLimitKey, DefaultForwardLimit);
            })
            .Validate(options => options.ForwardLimit >= 1, $"'{ForwardLimitKey}' must be at least 1.");

        return services;
    }
}
