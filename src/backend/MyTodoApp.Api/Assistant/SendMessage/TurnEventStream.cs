using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Api.Assistant.SendMessage;

/// <summary>
/// The turn's event stream, made sure to end. The handler stored the turn as <c>Running</c>; only its stream stores
/// the result, in a <c>finally</c>. That <c>finally</c> runs only if the stream was started: disposing an async
/// iterator that never ran <c>MoveNextAsync</c> runs none of its code. So if nobody reads this stream (the request was
/// aborted before the result ran, or the result failed before reading), <see cref="DisposeAsync"/> starts it once with
/// a cancelled token and disposes it: the model is not called and the turn ends as <c>Interrupted</c>, instead of
/// blocking the user's next message for two minutes (SPEC 11.7).
/// Can be read once. Not thread-safe: it is read, then disposed, by the same request.
/// It does not stop a running turn: the handler got <c>RequestAborted</c> as its token, and that is the only token
/// that cancels the model call. A reader's token is ignored (the event stream result doesn't pass one on anyway).
/// </summary>
internal sealed class TurnEventStream
    : IAsyncEnumerable<AssistantEvent>, IAsyncEnumerator<AssistantEvent>, IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly IAsyncEnumerator<AssistantEvent> _events;
    private bool _taken;
    private bool _started;
    private bool _ended;

    public TurnEventStream(IAsyncEnumerable<AssistantEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        // Creating the enumerator runs nothing yet. Its token is ours, used only to start an unread stream cancelled.
        _events = events.GetAsyncEnumerator(_stop.Token);
    }

    public AssistantEvent Current => _events.Current;

    /// <param name="cancellationToken">Ignored: the handler's token (<c>RequestAborted</c>) stops the turn.</param>
    public IAsyncEnumerator<AssistantEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (_taken || _ended)
        {
            throw new InvalidOperationException("The turn's events can be read only once.");
        }

        _taken = true;
        return this;
    }

    public ValueTask<bool> MoveNextAsync()
    {
        ObjectDisposedException.ThrowIf(_ended, this);
        _started = true;
        return _events.MoveNextAsync();
    }

    /// <summary>Ends the stream; an unread one is first started, already cancelled, so the turn is stored.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        try
        {
            if (!_started)
            {
                await _stop.CancelAsync();
                try
                {
                    // Runs the handler up to its first step, which sees the cancelled token; its finally stores the
                    // turn as Interrupted. An event it may still return is not sent anywhere.
                    await _events.MoveNextAsync();
                }
                catch (OperationCanceledException)
                {
                    // Expected: nobody is listening.
                }
            }
        }
        finally
        {
            // After a first step, this runs the handler's finally if it is still waiting at an event.
            await _events.DisposeAsync();
            _stop.Dispose();
        }
    }
}
