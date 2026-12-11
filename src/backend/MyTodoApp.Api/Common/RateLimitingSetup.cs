using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MyTodoApp.Api.Assistant.SendMessage;

namespace MyTodoApp.Api.Common;

/// <summary>
/// The built-in rate limiter (SPEC 5.6, 10.2, ADR-011): policy <see cref="AuthPolicy"/>, a fixed window per client IP
/// shared by register, login and <c>DELETE /auth/me</c>. <c>PermitLimit</c> / <c>Window</c> come from
/// <c>RateLimiting:Auth</c> (defaults 10 per minute) so tests can raise them. Rejections are <c>429</c>
/// ProblemDetails with <c>Retry-After</c>, logged at Warning without the IP (SPEC 10.11).
/// The assistant's per-user limit (SPEC 11.10) is not a policy here, because this limiter runs before authentication:
/// it is an endpoint filter on endpoint 22 (<see cref="SendMessageRateLimitFilter"/>), configured from
/// <c>RateLimiting:Assistant</c> (defaults 10 per minute).
/// </summary>
public static partial class RateLimitingSetup
{
    public const string AuthPolicy = "auth";
    public const string AuthSectionName = "RateLimiting:Auth";
    public const string AssistantSectionName = "RateLimiting:Assistant";
    public const string RejectedDetail = "Too many requests. Try again later.";

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<AuthRateLimitOptions>()
            .BindConfiguration(AuthSectionName)
            .Validate(o => o.PermitLimit >= 1 && o.Window > TimeSpan.Zero, $"'{AuthSectionName}' needs PermitLimit >= 1 and a positive Window.")
            .ValidateOnStart();

        services.AddOptions<AssistantRateLimitOptions>()
            .BindConfiguration(AssistantSectionName)
            .Validate(o => o.PermitLimit >= 1 && o.Window > TimeSpan.Zero, $"'{AssistantSectionName}' needs PermitLimit >= 1 and a positive Window.")
            .ValidateOnStart();
        services.AddSingleton<SendMessageRateLimiter>();

        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(AuthPolicy, httpContext =>
            {
                var limits = httpContext.RequestServices.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;
                // Client IP, set by the forwarded headers middleware from X-Forwarded-For.
                var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(
                    clientIp,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limits.PermitLimit,
                        Window = limits.Window,
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    });
            });
            options.OnRejected = OnRejectedAsync;
        });
    }

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken ct)
    {
        var httpContext = context.HttpContext;
        var services = httpContext.RequestServices;
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var value)
            ? value
            : services.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value.Window;
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimitingSetup).FullName!);
        LogRejected(logger, httpContext.Request.Method, httpContext.Request.Path);

        await ProblemDetailsWriter.WriteAsync(
            httpContext,
            services.GetRequiredService<IProblemDetailsService>(),
            new ProblemDetails { Status = StatusCodes.Status429TooManyRequests, Detail = RejectedDetail },
            ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit exceeded for {RequestMethod} {RequestPath}")]
    private static partial void LogRejected(ILogger logger, string requestMethod, PathString requestPath);

    /// <summary>Configuration section <c>RateLimiting:Auth</c>.</summary>
    public sealed class AuthRateLimitOptions
    {
        public int PermitLimit { get; set; } = 10;

        public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
    }

    /// <summary>Configuration section <c>RateLimiting:Assistant</c>: requests per user and window on endpoint 22.</summary>
    public sealed class AssistantRateLimitOptions
    {
        public int PermitLimit { get; set; } = 10;

        public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
    }
}
