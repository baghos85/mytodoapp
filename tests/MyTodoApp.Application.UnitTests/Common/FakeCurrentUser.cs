using MyTodoApp.Application.Common;

namespace MyTodoApp.Application.UnitTests.Common;

/// <summary>Hand-written <see cref="ICurrentUser"/> for handler tests: a fixed user id.</summary>
public sealed class FakeCurrentUser(Guid userId) : ICurrentUser
{
    public FakeCurrentUser()
        : this(Guid.CreateVersion7())
    {
    }

    public Guid UserId { get; } = userId;
}
