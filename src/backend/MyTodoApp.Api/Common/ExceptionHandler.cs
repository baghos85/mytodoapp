using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Api.Common;

/// <summary>
/// The single global exception handler (SPEC 4.1, 10.3). Maps domain exceptions to ProblemDetails
/// (404 / 409 / 403 / 401 / 400 with <c>errors[field]</c>; 429 for a used-up assistant limit) and request binding errors
/// (<see cref="BadHttpRequestException"/>) to their own status (400) without the framework's message. Anything else becomes a generic 500 that never
/// contains the exception message or stack trace, and is logged at Error with the trace id returned to the client.
/// A domain exception with a technical cause (a lost race, or a bug that looks like one) is logged at Warning with that
/// cause.
/// </summary>
public sealed partial class ExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ExceptionHandler> logger) : IExceptionHandler
{
    public const string UnexpectedErrorTitle = "An unexpected error occurred.";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            DomainValidationException e => new HttpValidationProblemDetails(
                new Dictionary<string, string[]> { [JsonNamingPolicy.CamelCase.ConvertName(e.Field)] = [e.Message] })
            {
                Status = StatusCodes.Status400BadRequest,
            },
            NotFoundException e => Create(StatusCodes.Status404NotFound, e.Message),
            ConflictException e => Create(StatusCodes.Status409Conflict, e.Message),
            ForbiddenException e => Create(StatusCodes.Status403Forbidden, e.Message),
            AssistantLimitReachedException e => CreateLimitReached(e),
            // No detail: the same body as every other 401. The cookie is left alone, like GET and DELETE /auth/me do.
            AccountNotFoundException => Create(StatusCodes.Status401Unauthorized, detail: null),
            // Malformed JSON, wrong JSON types, missing body (thrown because ThrowOnBadRequest is on, see Program.cs).
            // The framework message names parameters and types, so it is not returned. Client error: no Error log.
            BadHttpRequestException e => Create(e.StatusCode, detail: null),
            _ => CreateUnexpectedErrorProblem(httpContext, exception),
        };

        if (exception is DomainException { InnerException: { } cause })
        {
            LogConflictCause(
                cause,
                httpContext.Request.Method,
                httpContext.Request.Path,
                ProblemDetailsWriter.GetTraceId(httpContext));
        }

        await ProblemDetailsWriter.WriteAsync(httpContext, problemDetailsService, problem, cancellationToken);
        return true;
    }

    private static ProblemDetails Create(int status, string? detail) => new() { Status = status, Detail = detail };

    // SPEC 11.4: the code tells the client which limit it is; resetsAt is an ISO 8601 UTC time.
    private static ProblemDetails CreateLimitReached(AssistantLimitReachedException exception)
    {
        var problem = Create(StatusCodes.Status429TooManyRequests, exception.Message);
        problem.Extensions["code"] = exception.Limit == AssistantLimit.User ? "userLimit" : "appLimit";
        problem.Extensions["resetsAt"] = exception.ResetsAt.UtcDateTime;
        return problem;
    }

    private ProblemDetails CreateUnexpectedErrorProblem(HttpContext httpContext, Exception exception)
    {
        LogUnexpectedException(
            exception,
            httpContext.Request.Method,
            httpContext.Request.Path,
            ProblemDetailsWriter.GetTraceId(httpContext));

        return new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = UnexpectedErrorTitle,
        };
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Concurrent change conflict while handling {RequestMethod} {RequestPath} (trace id {TraceId})")]
    private partial void LogConflictCause(
        Exception exception, string requestMethod, PathString requestPath, string traceId);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Unexpected exception while handling {RequestMethod} {RequestPath} (trace id {TraceId})")]
    private partial void LogUnexpectedException(
        Exception exception, string requestMethod, PathString requestPath, string traceId);
}
