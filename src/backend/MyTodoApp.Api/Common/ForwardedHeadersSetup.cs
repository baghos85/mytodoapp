using Microsoft.AspNetCore.HttpOverrides;

namespace MyTodoApp.Api.Common;

/// <summary>
/// Client IP and scheme from <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> (SPEC 10.2, ADR-009): the API is only
/// reachable through the Container Apps ingress and nginx, so the known proxy lists are cleared and the number of
/// trusted hops is fixed by <c>ForwardedHeaders:ForwardLimit</c> (default <see cref="DefaultForwardLimit"/>:
/// external ingress -> nginx -> internal ingress). The rate limiter partitions on the resulting client IP.
/// <c>UseForwardedHeaders()</c> must be the first middleware (before <c>UseExceptionHandler()</c>).
/// </summary>
public static class ForwardedHeadersSetup
{
    public const string ForwardLimitKey = "ForwardedHeaders:ForwardLimit";
    public const int DefaultForwardLimit = 2;

    public static IServiceCollection AddApiForwardedHeaders(this IServiceCollection services)
    {
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
                options.ForwardLimit = configuration.GetValue(ForwardLimitKey, DefaultForwardLimit);
            })
            // Never unlimited (null) or 0: a client could spoof its IP with its own X-Forwarded-For entries.
            .Validate(options => options.ForwardLimit >= 1, $"'{ForwardLimitKey}' must be at least 1.");

        return services;
    }
}
