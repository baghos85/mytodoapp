using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using MyTodoApp.Api.Common;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Assistant.SendMessage;

/// <summary>
/// Endpoint filter of endpoint 22 (SPEC 11.10): the signed-in user's rate limit (<see cref="SendMessageRateLimiter"/>).
/// It runs after authentication and authorization, which the global rate limiter can't (it runs before them), and
/// before the handler, so a rejected request stores no turn and reserves no budget. A rejection is <c>429</c>
/// ProblemDetails with extension <c>code: "rateLimit"</c> and <c>Retry-After</c> (whole seconds until the next window),
/// logged at Warning like the auth limit, without the user.
/// </summary>
internal sealed partial class SendMessageRateLimitFilter(
    SendMessageRateLimiter limiter,
    ICurrentUser currentUser,
    IProblemDetailsService problemDetailsService,
    ILogger<SendMessageRateLimitFilter> logger) : IEndpointFilter
{
    public const string Code = "rateLimit";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (limiter.TryAcquire(currentUser.UserId, out var retryAfter))
        {
            return await next(context);
        }

        var httpContext = context.HttpContext;
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        LogRejected(logger, httpContext.Request.Method, httpContext.Request.Path);

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Detail = RateLimitingSetup.RejectedDetail,
        };
        problem.Extensions["code"] = Code;
        await ProblemDetailsWriter.WriteAsync(httpContext, problemDetailsService, problem, httpContext.RequestAborted);
        return Results.Empty;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit exceeded for {RequestMethod} {RequestPath}")]
    private static partial void LogRejected(ILogger logger, string requestMethod, PathString requestPath);
}
