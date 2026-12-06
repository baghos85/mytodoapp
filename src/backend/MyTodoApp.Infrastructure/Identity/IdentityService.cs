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
    /// <summary>Identity's error code when the user row's <c>ConcurrencyStamp</c> changed since it was loaded.</summary>
    internal const string ConcurrencyFailureCode = nameof(IdentityErrorDescriber.ConcurrencyFailure);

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
    /// One transaction (<see cref="AppDbContext.ExecuteInTransactionAsync"/>: execution strategy; a lost race
    /// rolls everything back and is a <c>409</c>): delete the user's assistant turns, assistant usage, tasks, their
    /// lists, then the Identity user (its claims, logins and tokens cascade; unused in v1). These are deleted
    /// explicitly, row by row by primary key (ADR-029), so no statement scans and locks other users' rows (#70).
    /// The app-wide usage has no user data and stays (SPEC 11.12).
    /// If the user row changed meanwhile (e.g. a sign-in on another device), Identity reports a concurrency failure,
    /// which counts as a lost race.
    /// </summary>
    public Task DeleteUserAndDataAsync(Guid userId, CancellationToken ct) =>
        context.ExecuteInTransactionAsync(
            async token =>
            {
                // Turns first (SPEC 11.12). At most 26 rows (25 kept + 1 running), so they are simply loaded, like lists.
                context.AssistantTurns.RemoveRange(
                    await context.AssistantTurns.Where(t => t.UserId == userId).ToListAsync(token));
                await context.SaveChangesAsync(token);

                // Then the usage: one row per month, so it is simply loaded too.
                context.AssistantUsage.RemoveRange(
                    await context.AssistantUsage.Where(u => u.UserId == userId).ToListAsync(token));
                await context.SaveChangesAsync(token);

                await context.DeleteTasksAsync(userId, _ => true, token);
                // At most ~100 small rows (SPEC 3.4), so the lists are simply loaded.
                context.TaskLists.RemoveRange(
                    await context.TaskLists.Where(l => l.UserId == userId).ToListAsync(token));
                await context.SaveChangesAsync(token);

                var user = await userManager.FindByIdAsync(userId.ToString());
                if (user is null)
                {
                    return;
                }

                var result = await userManager.DeleteAsync(user);
                if (result.Errors.Any(e => e.Code == ConcurrencyFailureCode))
                {
                    throw new DbUpdateConcurrencyException("The user changed while it was being deleted.");
                }

                if (!result.Succeeded)
                {
                    // Error codes only: descriptions may contain user data.
                    throw new InvalidOperationException(
                        "Deleting the user failed: " + string.Join(", ", result.Errors.Select(e => e.Code)));
                }
            },
            ct);
}
