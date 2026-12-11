using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using MyTodoApp.Api.Common;

namespace MyTodoApp.Api.Assistant.SendMessage;

/// <summary>
/// The per-user rate limit of endpoint 22 (SPEC 11.10): <c>PermitLimit</c> requests per <c>Window</c> and user, from
/// <c>RateLimiting:Assistant</c> (defaults 10 per minute). A built-in <see cref="PartitionedRateLimiter{TResource}"/>
/// of fixed windows, one partition per user and window.
/// <para>
/// The built-in limiters measure time with their own clock, so the window is taken from <see cref="TimeProvider"/>:
/// windows are aligned to multiples of <c>Window</c> since 0001-01-01 UTC, and the window number is part of the
/// partition key. A new window is therefore a new, full partition, and tests move to it with their clock. Inside one
/// window the partition's own (real-time) window can't replenish early, because it started inside that window and is
/// as long. Old partitions are full again after their window and are then removed by the partitioned limiter as idle.
/// A rejected request does not use a permit. Counts are per replica (SPEC 11.10).
/// </para>
/// </summary>
public sealed class SendMessageRateLimiter : IDisposable
{
    private readonly TimeProvider _timeProvider;
    private readonly long _windowTicks;
    private readonly PartitionedRateLimiter<(Guid UserId, long Window)> _limiter;

    public SendMessageRateLimiter(
        IOptions<RateLimitingSetup.AssistantRateLimitOptions> options, TimeProvider timeProvider)
    {
        var limits = options.Value;
        _timeProvider = timeProvider;
        _windowTicks = limits.Window.Ticks;
        _limiter = PartitionedRateLimiter.Create<(Guid UserId, long Window), (Guid UserId, long Window)>(
            key => RateLimitPartition.GetFixedWindowLimiter(
                key,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = limits.Window,
                    QueueLimit = 0,
                }));
    }

    /// <summary>
    /// Takes one permit of <paramref name="userId"/>'s current window. If none is left, returns <see langword="false"/>
    /// and how long until the next window starts.
    /// </summary>
    public bool TryAcquire(Guid userId, out TimeSpan retryAfter)
    {
        var nowTicks = _timeProvider.GetUtcNow().UtcTicks;
        var window = nowTicks / _windowTicks;

        // A fixed window's permits don't come back when the lease is disposed.
        using var lease = _limiter.AttemptAcquire((userId, window));
        retryAfter = lease.IsAcquired ? TimeSpan.Zero : TimeSpan.FromTicks(((window + 1) * _windowTicks) - nowTicks);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
