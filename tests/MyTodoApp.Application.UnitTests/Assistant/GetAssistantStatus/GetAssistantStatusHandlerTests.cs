using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.GetAssistantStatus;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.GetAssistantStatus;

public sealed class GetAssistantStatusHandlerTests : IDisposable
{
    // The default test clock is 2026-11-27 09:30 UTC: the allowance resets on 1 December.
    private static readonly DateTime December = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();
    private readonly FixedAccess _access = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task HandleAsync_NotAllowed_ReturnsNotAvailableWithoutUsage()
    {
        var userId = await _database.AddUserAsync(Ct);
        _access.Allowed = false;
        await SetUsageAsync(userId, _database.Time.GetUtcNow(), userNanoUsd: 2_000, appNanoUsd: 10_000);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(false, 0, null, null), status);
    }

    [Fact]
    public async Task HandleAsync_AllowedWithoutUsage_ReturnsAvailableZeroAndTheNextReset()
    {
        var userId = await _database.AddUserAsync(Ct);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, 0, null, December), status);
        Assert.Equal(DateTimeKind.Utc, status.ResetsAt!.Value.Kind);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(129, 12)]
    [InlineData(999, 99)]
    public async Task HandleAsync_PartOfTheAllowanceUsed_ReturnsThePercentRoundedDown(long used, int expectedPercent)
    {
        var userId = await _database.AddUserAsync(Ct);
        await SetUsageAsync(userId, _database.Time.GetUtcNow(), userNanoUsd: used, appNanoUsd: used);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, expectedPercent, null, December), status);
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(1_500)]
    public async Task HandleAsync_UserAllowanceUsedUp_Returns100AndUserLimit(long used)
    {
        var userId = await _database.AddUserAsync(Ct);
        await SetUsageAsync(userId, _database.Time.GetUtcNow(), userNanoUsd: used, appNanoUsd: used);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, 100, AssistantLimit.User, December), status);
    }

    [Fact]
    public async Task HandleAsync_AppLimitUsedUp_ReturnsTheUsersPercentAndAppLimit()
    {
        var userId = await _database.AddUserAsync(Ct);
        await SetUsageAsync(userId, _database.Time.GetUtcNow(), userNanoUsd: 500, appNanoUsd: 10_000);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, 50, AssistantLimit.App, December), status);
    }

    [Fact]
    public async Task HandleAsync_BothLimitsUsedUp_ReturnsUserLimitFirst()
    {
        var userId = await _database.AddUserAsync(Ct);
        await SetUsageAsync(userId, _database.Time.GetUtcNow(), userNanoUsd: 1_000, appNanoUsd: 10_000);

        var status = await HandleAsync(userId);

        Assert.Equal(AssistantLimit.User, status.LimitReached);
    }

    [Fact]
    public async Task HandleAsync_UsageOfLastMonth_DoesNotCount()
    {
        var userId = await _database.AddUserAsync(Ct);
        await SetUsageAsync(userId, _database.Time.GetUtcNow().AddMonths(-1), userNanoUsd: 1_000, appNanoUsd: 10_000);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, 0, null, December), status);
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersUsage_DoesNotCountForMe()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherId = await _database.AddUserAsync(Ct);
        await SetUsageAsync(otherId, _database.Time.GetUtcNow(), userNanoUsd: 1_000, appNanoUsd: 1_000);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, 0, null, December), status);
    }

    [Fact]
    public async Task HandleAsync_InDecember_ResetsOnTheFirstOfJanuaryUtc()
    {
        var userId = await _database.AddUserAsync(Ct);
        _database.Time.UtcNow = new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero);

        var status = await HandleAsync(userId);

        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), status.ResetsAt);
    }

    [Fact]
    public async Task HandleAsync_ZeroAllowance_Returns100AndUserLimit()
    {
        var userId = await _database.AddUserAsync(Ct);
        _access.Limits = new AssistantLimits(UserNanoUsd: 0, AppNanoUsd: 10_000);

        var status = await HandleAsync(userId);

        Assert.Equal(new AssistantStatusDto(true, 100, AssistantLimit.User, December), status);
    }

    private async Task<AssistantStatusDto> HandleAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        var handler = new GetAssistantStatusHandler(context, new FakeCurrentUser(userId), _access, _database.Time);
        return await handler.HandleAsync(new GetAssistantStatusQuery(), Ct);
    }

    // The usage rows of the month that contains <paramref name="when"/> with the given costs.
    private async Task SetUsageAsync(Guid userId, DateTimeOffset when, long userNanoUsd, long appNanoUsd)
    {
        await using var context = _database.CreateContext();
        var month = AssistantMonth.Of(when);
        context.AddRange(AssistantUsage.Start(userId, when), AssistantAppUsage.Start(when));
        await context.SaveChangesAsync(Ct);
        await context.AssistantUsage
            .Where(u => u.UserId == userId && u.Month == month)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.CostNanoUsd, userNanoUsd), Ct);
        await context.AssistantAppUsage
            .Where(a => a.Month == month)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.CostNanoUsd, appNanoUsd), Ct);
    }

    // Limits small enough to count by hand: the user 1,000 nano-dollars, the app 10,000.
    private sealed class FixedAccess : IAssistantAccess
    {
        public bool Allowed { get; set; } = true;

        public AssistantLimits Limits { get; set; } = new(UserNanoUsd: 1_000, AppNanoUsd: 10_000);

        public bool IsAllowed(Guid userId) => Allowed;

        public AssistantLimits LimitsFor(Guid userId) => Limits;
    }
}
