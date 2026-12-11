using Microsoft.Extensions.Options;
using MyTodoApp.Api.Assistant.SendMessage;
using MyTodoApp.Api.Common;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Assistant.SendMessage;

/// <summary>
/// The per-user fixed window of endpoint 22 (SPEC 11.10) on its own, without a host or database: windows follow the
/// <see cref="TimeProvider"/>, are aligned to multiples of the window length, and are counted per user.
/// </summary>
public sealed class SendMessageRateLimiterTests
{
    // 20 seconds into a minute.
    private static readonly DateTimeOffset Now = new(2030, 6, 15, 10, 0, 20, TimeSpan.Zero);

    [Fact]
    public void TryAcquire_UpToThePermitLimit_Acquires()
    {
        using var limiter = CreateLimiter(new FixedTimeProvider(Now), permitLimit: 3);
        var userId = Guid.NewGuid();

        Assert.True(limiter.TryAcquire(userId, out _));
        Assert.True(limiter.TryAcquire(userId, out _));
        Assert.True(limiter.TryAcquire(userId, out var retryAfter));
        Assert.Equal(TimeSpan.Zero, retryAfter);
    }

    [Fact]
    public void TryAcquire_OverThePermitLimit_IsRejectedUntilTheNextAlignedWindow()
    {
        using var limiter = CreateLimiter(new FixedTimeProvider(Now), permitLimit: 1);
        var userId = Guid.NewGuid();
        Assert.True(limiter.TryAcquire(userId, out _));

        Assert.False(limiter.TryAcquire(userId, out var retryAfter));

        Assert.Equal(TimeSpan.FromSeconds(40), retryAfter);
    }

    [Fact]
    public void TryAcquire_Rejected_DoesNotUseAPermitOfTheNextWindow()
    {
        var time = new FixedTimeProvider(Now);
        using var limiter = CreateLimiter(time, permitLimit: 1);
        var userId = Guid.NewGuid();
        Assert.True(limiter.TryAcquire(userId, out _));
        Assert.False(limiter.TryAcquire(userId, out _));
        Assert.False(limiter.TryAcquire(userId, out _));

        time.Advance(TimeSpan.FromSeconds(40));

        Assert.True(limiter.TryAcquire(userId, out _));
        Assert.False(limiter.TryAcquire(userId, out var retryAfter));
        Assert.Equal(TimeSpan.FromMinutes(1), retryAfter);
    }

    [Fact]
    public void TryAcquire_JustBeforeTheWindowEnds_IsStillRejected()
    {
        var time = new FixedTimeProvider(Now);
        using var limiter = CreateLimiter(time, permitLimit: 1);
        var userId = Guid.NewGuid();
        Assert.True(limiter.TryAcquire(userId, out _));

        time.Advance(TimeSpan.FromSeconds(40) - TimeSpan.FromTicks(1));

        Assert.False(limiter.TryAcquire(userId, out var retryAfter));
        Assert.Equal(TimeSpan.FromTicks(1), retryAfter);
    }

    [Fact]
    public void TryAcquire_OtherUser_HasItsOwnWindow()
    {
        using var limiter = CreateLimiter(new FixedTimeProvider(Now), permitLimit: 1);
        var userId = Guid.NewGuid();
        Assert.True(limiter.TryAcquire(userId, out _));
        Assert.False(limiter.TryAcquire(userId, out _));

        Assert.True(limiter.TryAcquire(Guid.NewGuid(), out _));
    }

    [Fact]
    public void TryAcquire_ConfiguredWindow_AlignsToItsLength()
    {
        // 10:00:20 is 20 seconds into a window of 5 minutes (10:00 to 10:05).
        using var limiter = CreateLimiter(new FixedTimeProvider(Now), permitLimit: 1, TimeSpan.FromMinutes(5));
        var userId = Guid.NewGuid();
        Assert.True(limiter.TryAcquire(userId, out _));

        Assert.False(limiter.TryAcquire(userId, out var retryAfter));

        Assert.Equal(TimeSpan.FromSeconds(280), retryAfter);
    }

    private static SendMessageRateLimiter CreateLimiter(TimeProvider time, int permitLimit, TimeSpan? window = null) =>
        new(
            Options.Create(new RateLimitingSetup.AssistantRateLimitOptions
            {
                PermitLimit = permitLimit,
                Window = window ?? TimeSpan.FromMinutes(1),
            }),
            time);
}
