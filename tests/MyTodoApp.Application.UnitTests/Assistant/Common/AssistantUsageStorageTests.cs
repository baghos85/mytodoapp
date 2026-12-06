using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantUsageStorageTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task SaveChangesAsync_UserUsage_ReadsBackTheSame()
    {
        var userId = await _database.AddUserAsync(Ct);
        await SaveAsync(AssistantUsage.Start(userId, _database.Time.GetUtcNow()));

        await using var context = _database.CreateContext();
        var stored = await context.AssistantUsage.SingleAsync(u => u.UserId == userId, Ct);

        Assert.Equal(AssistantMonth.Of(_database.Time.GetUtcNow()), stored.Month);
        Assert.Equal(0, stored.CostNanoUsd);
    }

    [Fact]
    public async Task SaveChangesAsync_SameUserAndMonthTwice_IsRejected()
    {
        var userId = await _database.AddUserAsync(Ct);
        await SaveAsync(AssistantUsage.Start(userId, _database.Time.GetUtcNow()));

        await Assert.ThrowsAsync<DbUpdateException>(
            () => SaveAsync(AssistantUsage.Start(userId, _database.Time.GetUtcNow())));
    }

    [Fact]
    public async Task SaveChangesAsync_SameUserNextMonth_IsAllowed()
    {
        var userId = await _database.AddUserAsync(Ct);
        var now = _database.Time.GetUtcNow();
        await SaveAsync(AssistantUsage.Start(userId, now));

        await SaveAsync(AssistantUsage.Start(userId, now.AddMonths(1)));

        await using var context = _database.CreateContext();
        Assert.Equal(2, await context.AssistantUsage.CountAsync(u => u.UserId == userId, Ct));
    }

    [Fact]
    public async Task SaveChangesAsync_UsageOfAnUnknownUser_IsRejected()
    {
        await Assert.ThrowsAsync<DbUpdateException>(
            () => SaveAsync(AssistantUsage.Start(Guid.CreateVersion7(), _database.Time.GetUtcNow())));
    }

    [Fact]
    public async Task SaveChangesAsync_SameAppMonthTwice_IsRejected()
    {
        await SaveAsync(AssistantAppUsage.Start(_database.Time.GetUtcNow()));

        await Assert.ThrowsAsync<DbUpdateException>(
            () => SaveAsync(AssistantAppUsage.Start(_database.Time.GetUtcNow())));
    }

    private async Task SaveAsync(object row)
    {
        await using var context = _database.CreateContext();
        context.Add(row);
        await context.SaveChangesAsync(Ct);
    }
}
