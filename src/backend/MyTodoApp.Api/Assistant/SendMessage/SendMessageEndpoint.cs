using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Assistant.SendMessage;

/// <summary>
/// Endpoint 22, <c>POST /api/v1/assistant/messages</c> (SPEC 11.4, 11.5, 11.13): <c>200</c> with
/// <c>text/event-stream</c>, one <c>data:</c> line of JSON per event (its <c>type</c> from the polymorphic
/// <see cref="AssistantEvent"/>, camelCase, no <c>event:</c> line). Every check of the handler runs before the stream,
/// so its failures are normal ProblemDetails: <c>400</c> validation, <c>403</c> not available, <c>409</c> already sent
/// or still answering, <c>429</c> <c>userLimit</c> / <c>appLimit</c>. Before the handler, the per-user rate limit
/// (<see cref="SendMessageRateLimitFilter"/>) answers <c>429</c> <c>rateLimit</c>. A client that leaves
/// (<c>RequestAborted</c>) stops the model call, and the turn ends as <c>Interrupted</c>.
/// </summary>
public static class SendMessageEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/messages", HandleAsync)
            .WithName("SendAssistantMessage")
            .AddEndpointFilter<SendMessageRateLimitFilter>()
            .Produces<AssistantEvent>(StatusCodes.Status200OK, "text/event-stream")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

    internal static async Task<TurnStreamResult> HandleAsync(
        SendMessageRequest request,
        ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>> handler,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var command = new SendMessageCommand(request.ClientMessageId!.Value, request.Message!, request.TimeZone!);

        // From here on the turn is stored as Running, and only its stream ends it. The ct is RequestAborted: it stops
        // the model call when the client leaves.
        var events = new TurnEventStream(await handler.HandleAsync(command, ct));

        // The result ends the stream in any case. This is a second net, for the unlikely case that the result never
        // runs: the server disposes it when the request is finished. Ending it twice is harmless.
        httpContext.Response.RegisterForDisposeAsync(events);
        return new TurnStreamResult(events);
    }
}
