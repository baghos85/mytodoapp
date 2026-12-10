using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Api.Assistant.SendMessage;

/// <summary>
/// The <c>200</c> answer of endpoint 22: the turn's events through <c>TypedResults.ServerSentEvents</c> (SPEC 11.5,
/// 11.13), plus <c>X-Accel-Buffering: no</c>. Whatever happens while it runs, the stream is ended before the request
/// is: a client that is already gone gets nothing and the model is not called, and if anything fails before the first
/// event was read, the unread stream is still ended (<see cref="TurnEventStream"/>), so the turn is stored as
/// <c>Interrupted</c>.
/// </summary>
internal sealed class TurnStreamResult(TurnEventStream events) : IResult
{
    /// <summary>Turns off nginx's response buffering for this response only, so events arrive one by one.</summary>
    public const string NoProxyBufferingHeader = "X-Accel-Buffering";

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        try
        {
            if (httpContext.RequestAborted.IsCancellationRequested)
            {
                // Nobody is listening any more: the finally ends the turn without calling the model.
                return;
            }

            httpContext.Response.Headers[NoProxyBufferingHeader] = "no";

            // Sets text/event-stream and "Cache-Control: no-cache,no-store", turns off response buffering, and writes
            // each event as one "data:" line of JSON with the app's JSON options (camelCase; the "type" discriminator
            // of AssistantEvent). It stops writing when the client leaves, but that doesn't reach the turn: only the
            // handler's own token, RequestAborted, stops the turn and its model call.
            await TypedResults.ServerSentEvents<AssistantEvent>(events).ExecuteAsync(httpContext);
        }
        finally
        {
            await events.DisposeAsync();
        }
    }
}
