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
    /// tasks (explicitly, <c>Tasks.UserId</c> has no cascade), their lists, then the Identity user (its claims,
    /// logins and tokens cascade).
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

                await context.Tasks.Where(t => t.UserId == id).ExecuteDeleteAsync(token);
                await context.TaskLists.Where(l => l.UserId == id).ExecuteDeleteAsync(token);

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
