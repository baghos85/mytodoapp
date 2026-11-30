using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Infrastructure.Identity;

/// <summary>
/// <see cref="IIdentityService"/> over <see cref="UserManager{TUser}"/>. The user store uses the same scoped
/// <see cref="AppDbContext"/>, so the account deletion's explicit transaction also covers <c>UserManager.DeleteAsync</c>.
/// </summary>
internal sealed class IdentityService(UserManager<User> userManager, AppDbContext context) : IIdentityService
{
    public async Task<string?> FindEmailAsync(Guid userId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user?.Email;
    }

    public async Task<bool> UserExistsAsync(Guid userId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return await userManager.FindByIdAsync(userId.ToString()) is not null;
    }

    public async Task<bool> CheckPasswordAsync(Guid userId, string password, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is not null && await userManager.CheckPasswordAsync(user, password);
    }

    /// <summary>
    /// Inside the execution strategy (retry on transient SQL errors, SPEC 10.4), one transaction: delete the user's
    /// tasks, their lists, then the Identity user (its claims, logins and tokens cascade; unused in v1).
    /// Tasks and lists have no database cascade and are deleted by primary key (ADR-029), so every <c>DELETE</c> is a
    /// clustered index seek that locks only this user's rows: no key-range locks from cascades and no table scans
    /// that lock other users' rows (#70). Reading them first holds no locks until commit.
    /// </summary>
    public async Task DeleteUserAndDataAsync(Guid userId, CancellationToken ct)
    {
        var strategy = context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(
            userId,
            async (_, id, token) =>
            {
                // A retried attempt must not see entities tracked by the failed one.
                context.ChangeTracker.Clear();
                await using var transaction = await context.Database.BeginTransactionAsync(token);

                context.Tasks.RemoveRange(await context.Tasks.Where(t => t.UserId == id).ToListAsync(token));
                context.TaskLists.RemoveRange(await context.TaskLists.Where(l => l.UserId == id).ToListAsync(token));
                await context.SaveChangesAsync(token);

                var user = await userManager.FindByIdAsync(id.ToString());
                if (user is not null)
                {
                    var result = await userManager.DeleteAsync(user);
                    if (!result.Succeeded)
                    {
                        // Error codes only: descriptions may contain user data.
                        throw new InvalidOperationException(
                            "Deleting the user failed: " + string.Join(", ", result.Errors.Select(e => e.Code)));
                    }
                }

                await transaction.CommitAsync(token);
                return true;
            },
            verifySucceeded: null,
            ct);
    }
}
