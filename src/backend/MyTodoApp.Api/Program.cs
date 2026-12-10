using MyTodoApp.Api.Accounts;
using MyTodoApp.Api.Assistant;
using MyTodoApp.Api.Common;
using MyTodoApp.Api.TaskLists;
using MyTodoApp.Api.Tasks;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Common;

var builder = WebApplication.CreateBuilder(args);

// Fail fast on DI mistakes (missing registrations, captive dependencies) while developing (SPEC 10.3).
builder.Host.UseDefaultServiceProvider((context, options) =>
{
    var isDevelopment = context.HostingEnvironment.IsDevelopment();
    options.ValidateScopes = isDevelopment;
    options.ValidateOnBuild = isDevelopment;
});

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration);

// Code injects TimeProvider, never DateTime.Now/UtcNow; tests swap in a FixedTimeProvider.
builder.Services.AddSingleton(TimeProvider.System);

// Errors are ProblemDetails (RFC 9457); the global ExceptionHandler maps domain and unexpected exceptions.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ValidationErrorKeys.ToCamelCase);
builder.Services.AddExceptionHandler<ExceptionHandler>();

// Request binding errors (malformed JSON, wrong types, missing body, non-JSON content type) throw
// BadHttpRequestException in every environment, so ExceptionHandler answers 400/415 as ProblemDetails
// (the framework default throws only in Development and returns an empty body elsewhere).
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// Built-in Minimal API validation: DataAnnotations / IValidatableObject on request records.
builder.Services.AddValidation();

builder.Services.AddApiJson();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// Identity cookie auth (SPEC 7.1, 10.2), client IP behind the proxies, auth rate limiting (SPEC 5.6).
builder.Services.AddApiAuth();
builder.Services.AddApiForwardedHeaders();
builder.Services.AddApiRateLimiting();

// Last registration: start-up must not wait for the Data Protection key ring in SQL (paused SQL on cold start).
builder.Services.RemoveDataProtectionStartupPreload();

var app = builder.Build();

// FIRST, before UseExceptionHandler() (SPEC 10.2): every later middleware sees the client IP and scheme.
app.UseForwardedHeaders();
app.UseExceptionHandler();
// Empty 4xx responses (unknown route 404, auth challenge 401, 403, 405, 415) get ProblemDetails bodies.
app.UseProblemDetailsStatusCodePages();

app.UseRouting();
// Before authentication: over-limit requests are rejected without decrypting cookies.
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi(); // /openapi/v1.json
}

// Anonymous liveness/readiness probe; does not touch the database (SPEC 4.8, ADR-016).
app.MapHealthChecks("/health").AllowAnonymous();

app.MapAccountsEndpoints();
app.MapTaskListsEndpoints();
app.MapTasksEndpoints();
app.MapAssistantEndpoints();

app.Run();
