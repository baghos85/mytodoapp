using MyTodoApp.Application.Common;

namespace MyTodoApp.Application.UnitTests.Common;

/// <summary>
/// Hand-written in-memory <see cref="IIdentityService"/> for handler tests: users are id -> (email, password);
/// records which users were deleted.
/// </summary>
public sealed class FakeIdentityService : IIdentityService
{
    private readonly Dictionary<Guid, (string Email, string Password)> _users = [];

    public List<Guid> DeletedUserIds { get; } = [];

    public FakeIdentityService AddUser(Guid userId, string email, string password)
    {
        _users[userId] = (email, password);
        return this;
    }

    public bool Exists(Guid userId) => _users.ContainsKey(userId);

    public Task<string?> FindEmailAsync(Guid userId, CancellationToken ct) =>
        Task.FromResult(_users.TryGetValue(userId, out var user) ? user.Email : null);

    public Task<bool> UserExistsAsync(Guid userId, CancellationToken ct) => Task.FromResult(Exists(userId));

    public Task<bool> CheckPasswordAsync(Guid userId, string password, CancellationToken ct) =>
        Task.FromResult(_users.TryGetValue(userId, out var user) && user.Password == password);

    public Task DeleteUserAndDataAsync(Guid userId, CancellationToken ct)
    {
        _users.Remove(userId);
        DeletedUserIds.Add(userId);
        return Task.CompletedTask;
    }
}
