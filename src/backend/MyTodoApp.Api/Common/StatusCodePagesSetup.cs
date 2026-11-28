using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MyTodoApp.Api.Common;

public static class StatusCodePagesSetup
{
    /// <summary>
    /// Gives every empty error response a ProblemDetails body (SPEC 4.1): unknown routes and unsupported auth
    /// endpoints (<c>404</c>), the authentication challenge (<c>401</c>) and forbid (<c>403</c>), the framework's
    /// <c>415</c> for a non-JSON <c>Content-Type</c> (set without throwing) and <c>405</c>.
    /// Responses that already have a body are left alone.
    /// </summary>
    public static IApplicationBuilder UseProblemDetailsStatusCodePages(this IApplicationBuilder app)
    {
        return app.UseStatusCodePages(WriteAsync);
    }

    private static Task WriteAsync(StatusCodeContext context)
    {
        var httpContext = context.HttpContext;
        var problemDetailsService = httpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
        return ProblemDetailsWriter.WriteAsync(
            httpContext,
            problemDetailsService,
            new ProblemDetails { Status = httpContext.Response.StatusCode },
            httpContext.RequestAborted);
    }
}
