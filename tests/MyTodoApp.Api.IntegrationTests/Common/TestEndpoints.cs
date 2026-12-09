using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Endpoints that exist only in the test host, to exercise cross-cutting behaviour (exception mapping, JSON)
/// before any feature endpoint exists. They are mapped after the app's own pipeline, so requests still pass
/// through the app's middleware (exception handler) exactly like feature endpoints.
/// </summary>
public static class TestEndpoints
{
    public const string Prefix = "/_test";

    /// <summary>Exception message that must never reach the client.</summary>
    public const string SecretMessage = "Sensitive internal detail 7f3c9a";

    private static readonly DateOnly December2026 = new(2026, 12, 1);

    public enum SamplePriority
    {
        Low = 1,
        VeryHigh = 2,
    }

    public sealed record SampleDto(SamplePriority Priority, string DisplayName);

    public sealed record SampleBody(string Title, DateOnly? DueDate, SamplePriority Priority);

    private static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix);

        group.MapGet("/not-found", () => Throw(new NotFoundException("Thing not found.")));
        group.MapGet("/conflict", () => Throw(new ConflictException("A thing with this name already exists.")));
        group.MapGet("/forbidden", () => Throw(new ForbiddenException("You may not do this.")));
        group.MapGet("/user-limit", () => Throw(new AssistantLimitReachedException(AssistantLimit.User, December2026)));
        group.MapGet("/app-limit", () => Throw(new AssistantLimitReachedException(AssistantLimit.App, December2026)));
        group.MapGet("/validation", () => Throw(new DomainValidationException("TimeZone", "The time zone is missing or unknown.")));
        group.MapGet("/unexpected", () => Throw(new InvalidOperationException(SecretMessage)));
        group.MapGet("/json", () => TypedResults.Ok(new SampleDto(SamplePriority.VeryHigh, "Sample")));
        group.MapPost("/body", (SampleBody body) => TypedResults.Ok(body));
        // What the forwarded headers middleware made of X-Forwarded-For / X-Forwarded-Proto.
        group.MapGet("/connection", (HttpContext context) => TypedResults.Ok(
            new ConnectionDto(context.Connection.RemoteIpAddress?.ToString(), context.Request.Scheme)));
    }

    public sealed record ConnectionDto(string? RemoteIp, string Scheme);

    private static IResult Throw(Exception exception) => throw exception;

    internal sealed class StartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseRouting();
            app.UseEndpoints(Map);
        };
    }
}
