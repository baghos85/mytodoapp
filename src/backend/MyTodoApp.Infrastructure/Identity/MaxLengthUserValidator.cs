using Microsoft.AspNetCore.Identity;

namespace MyTodoApp.Infrastructure.Identity;

/// <summary>
/// Rejects emails (and user names, which equal the email) longer than the <c>AspNetUsers</c> columns
/// (<see cref="MaxLength"/>, SPEC 5.5) with the Identity error code <c>InvalidEmail</c>, so registration answers
/// <c>400</c> instead of failing in the database. Identity's own validators don't check length.
/// </summary>
public sealed class MaxLengthUserValidator : IUserValidator<User>
{
    public const int MaxLength = 256;

    public static readonly IdentityError TooLongError = new()
    {
        Code = nameof(IdentityErrorDescriber.InvalidEmail),
        Description = $"The email must be at most {MaxLength} characters.",
    };

    public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var tooLong = user.Email?.Length > MaxLength || user.UserName?.Length > MaxLength;
        return Task.FromResult(tooLong ? IdentityResult.Failed(TooLongError) : IdentityResult.Success);
    }
}
