namespace MyTodoApp.Application.Common;

/// <summary>
/// The Application's access to Identity users (SPEC 10.3), implemented in Infrastructure over <c>UserManager</c>.
/// Users are not exposed through <see cref="IAppDbContext"/>.
/// </summary>
public interface IIdentityService
{
    /// <summary>The user's email, or <c>null</c> if the user doesn't exist (e.g. deleted on another device).</summary>
    Task<string?> FindEmailAsync(Guid userId, CancellationToken ct);

    /// <summary>Whether the user exists (<c>false</c> e.g. after the account was deleted on another device).</summary>
    Task<bool> UserExistsAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Whether <paramref name="password"/> is the user's current password. <c>false</c> if the user doesn't exist.
    /// Does not count towards lockout.
    /// </summary>
    Task<bool> CheckPasswordAsync(Guid userId, string password, CancellationToken ct);

    /// <summary>
    /// Permanently deletes the user's assistant turns and usage, tasks, then their lists, then the Identity user, in one
    /// transaction
    /// (SPEC 10.4). Does nothing if the user doesn't exist.
    /// </summary>
    /// <exception cref="Domain.Common.ConflictException">
    /// After the rows were read (task ids, then lists, then the user), another device added or deleted a task or list, or
    /// changed the user row; nothing is deleted. Task edits and moves and list renames are not detected (SPEC 4.4).
    /// </exception>
    Task DeleteUserAndDataAsync(Guid userId, CancellationToken ct);
}
