using MyTodoApp.Application.Accounts.GetCurrentUser;
using MyTodoApp.Application.UnitTests.Common;

namespace MyTodoApp.Application.UnitTests.Accounts.GetCurrentUser;

public sealed class GetCurrentUserHandlerTests
{
    private readonly FakeCurrentUser _currentUser = new();
    private readonly FakeIdentityService _identity = new();

    [Fact]
    public async Task HandleAsync_UserExists_ReturnsIdAndEmail()
    {
        _identity.AddUser(_currentUser.UserId, "ada@example.com", "Secret123");
        var handler = new GetCurrentUserHandler(_currentUser, _identity);

        var result = await handler.HandleAsync(new GetCurrentUserQuery(), TestContext.Current.CancellationToken);

        Assert.Equal(new CurrentUserDto(_currentUser.UserId, "ada@example.com"), result);
    }

    [Fact]
    public async Task HandleAsync_OtherUsersExist_ReturnsOnlyTheCurrentUser()
    {
        var other = Guid.CreateVersion7();
        _identity.AddUser(other, "grace@example.com", "Secret123");
        _identity.AddUser(_currentUser.UserId, "ada@example.com", "Secret123");
        var handler = new GetCurrentUserHandler(_currentUser, _identity);

        var result = await handler.HandleAsync(new GetCurrentUserQuery(), TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(_currentUser.UserId, result.Id);
        Assert.Equal("ada@example.com", result.Email);
    }

    [Fact]
    public async Task HandleAsync_UserNoLongerExists_ReturnsNull()
    {
        var handler = new GetCurrentUserHandler(_currentUser, _identity);

        var result = await handler.HandleAsync(new GetCurrentUserQuery(), TestContext.Current.CancellationToken);

        Assert.Null(result);
    }
}
