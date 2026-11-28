using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Application.UnitTests.Identity;

public sealed class MaxLengthUserValidatorTests
{
    private readonly MaxLengthUserValidator _validator = new();

    [Theory]
    [InlineData(256)]
    [InlineData(20)]
    public async Task ValidateAsync_EmailUpTo256Characters_Succeeds(int length)
    {
        var email = Email(length);

        var result = await _validator.ValidateAsync(null!, new User { Email = email, UserName = email });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task ValidateAsync_EmailLongerThan256Characters_FailsWithInvalidEmail()
    {
        var email = Email(257);

        var result = await _validator.ValidateAsync(null!, new User { Email = email, UserName = email });

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Equal("InvalidEmail", error.Code);
        Assert.DoesNotContain(email, error.Description, StringComparison.Ordinal);
    }

    private static string Email(int length) => new string('a', length - "@example.com".Length) + "@example.com";
}
