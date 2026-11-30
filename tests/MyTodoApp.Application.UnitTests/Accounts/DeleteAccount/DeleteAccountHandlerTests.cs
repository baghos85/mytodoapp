using Microsoft.Extensions.Logging;
using MyTodoApp.Application.Accounts.DeleteAccount;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.UnitTests.Accounts.DeleteAccount;

public sealed class DeleteAccountHandlerTests
{
    private const string Email = "ada@example.com";
    private const string Password = "Secret123";

    private readonly FakeCurrentUser _currentUser = new();
    private readonly FakeIdentityService _identity = new();
    private readonly CapturingLogger<DeleteAccountHandler> _logger = new();

    public DeleteAccountHandlerTests() => _identity.AddUser(_currentUser.UserId, Email, Password);

    private DeleteAccountHandler Handler => new(_currentUser, _identity, _logger);

    [Fact]
    public async Task HandleAsync_CorrectPassword_DeletesCurrentUserOnlyAndReturnsTrue()
    {
        var other = Guid.CreateVersion7();
        _identity.AddUser(other, "grace@example.com", Password);

        var deleted = await Handler.HandleAsync(new DeleteAccountCommand(Password), TestContext.Current.CancellationToken);

        Assert.True(deleted);
        Assert.Equal([_currentUser.UserId], _identity.DeletedUserIds);
        Assert.True(_identity.Exists(other));
    }

    [Fact]
    public async Task HandleAsync_CorrectPassword_LogsInformationWithUserIdAndNoEmail()
    {
        await Handler.HandleAsync(new DeleteAccountCommand(Password), TestContext.Current.CancellationToken);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("Account {UserId} deleted", entry.Property("{OriginalFormat}"));
        Assert.Equal(_currentUser.UserId, entry.Property("UserId"));
        Assert.DoesNotContain(Email, entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.All(entry.Properties, p => Assert.NotEqual(Email, p.Value as string));
    }

    [Theory]
    [InlineData("wrong-password")]
    [InlineData("secret123")]
    [InlineData("")]
    public async Task HandleAsync_WrongPassword_ThrowsValidationForPasswordAndDeletesNothing(string password)
    {
        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => Handler.HandleAsync(new DeleteAccountCommand(password), TestContext.Current.CancellationToken));

        Assert.Equal("password", exception.Field);
        Assert.Equal("Incorrect password.", exception.Message);
        Assert.Empty(_identity.DeletedUserIds);
        Assert.True(_identity.Exists(_currentUser.UserId));
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(Password)]
    [InlineData("wrong-password")]
    public async Task HandleAsync_UserNoLongerExists_ReturnsFalseAndDeletesNothing(string password)
    {
        var handler = new DeleteAccountHandler(new FakeCurrentUser(), _identity, _logger);

        var deleted = await handler.HandleAsync(new DeleteAccountCommand(password), TestContext.Current.CancellationToken);

        Assert.False(deleted);
        Assert.Empty(_identity.DeletedUserIds);
        Assert.True(_identity.Exists(_currentUser.UserId));
        Assert.Empty(_logger.Entries);
    }
}
