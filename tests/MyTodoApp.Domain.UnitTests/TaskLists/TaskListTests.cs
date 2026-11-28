using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.UnitTests.Common;

namespace MyTodoApp.Domain.UnitTests.TaskLists;

public sealed class TaskListTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private readonly FixedTimeProvider _time = new();

    [Fact]
    public void CreateInbox_ForUser_IsDefaultNamedInbox()
    {
        var inbox = TaskList.CreateInbox(UserId, _time.GetUtcNow());

        Assert.True(inbox.IsDefault);
        Assert.Equal("Inbox", inbox.Name);
        Assert.Equal(UserId, inbox.UserId);
        Assert.NotEqual(Guid.Empty, inbox.Id);
        Assert.Equal(7, inbox.Id.Version);
    }

    [Fact]
    public void Create_ValidName_SetsPropertiesAndUtcTimestamps()
    {
        var list = TaskList.Create(UserId, "Groceries", _time.GetUtcNow());

        Assert.False(list.IsDefault);
        Assert.Equal("Groceries", list.Name);
        Assert.Equal(UserId, list.UserId);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, list.CreatedAt);
        Assert.Equal(list.CreatedAt, list.UpdatedAt);
        Assert.Equal(DateTimeKind.Utc, list.CreatedAt.Kind);
    }

    [Fact]
    public void Create_NowWithOffset_StoresUtc()
    {
        var now = new DateTimeOffset(2026, 11, 27, 11, 30, 0, TimeSpan.FromHours(2));

        var list = TaskList.Create(UserId, "Work", now);

        Assert.Equal(new DateTime(2026, 11, 27, 9, 30, 0, DateTimeKind.Utc), list.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, list.CreatedAt.Kind);
    }

    [Fact]
    public void Create_NameWithSurroundingWhitespace_IsTrimmed()
    {
        var list = TaskList.Create(UserId, "  Groceries \t", _time.GetUtcNow());

        Assert.Equal("Groceries", list.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_BlankName_ThrowsDomainValidationException(string? name)
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => TaskList.Create(UserId, name!, _time.GetUtcNow()));

        Assert.Equal("name", exception.Field);
    }

    [Fact]
    public void Create_NameAtMaxLength_Succeeds()
    {
        var name = new string('a', TaskList.NameMaxLength);

        var list = TaskList.Create(UserId, name, _time.GetUtcNow());

        Assert.Equal(name, list.Name);
    }

    [Fact]
    public void Create_NameTooLong_ThrowsDomainValidationException()
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => TaskList.Create(UserId, new string('a', TaskList.NameMaxLength + 1), _time.GetUtcNow()));

        Assert.Equal("name", exception.Field);
    }

    [Fact]
    public void Rename_RegularList_ChangesNameAndUpdatedAt()
    {
        var list = TaskList.Create(UserId, "Groceries", _time.GetUtcNow());
        var createdAt = list.CreatedAt;
        _time.Advance(TimeSpan.FromMinutes(5));

        list.Rename("  Shopping ", _time.GetUtcNow());

        Assert.Equal("Shopping", list.Name);
        Assert.Equal(createdAt, list.CreatedAt);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, list.UpdatedAt);
    }

    [Fact]
    public void Rename_BlankName_ThrowsDomainValidationExceptionAndKeepsName()
    {
        var list = TaskList.Create(UserId, "Groceries", _time.GetUtcNow());

        var exception = Assert.Throws<DomainValidationException>(() => list.Rename("  ", _time.GetUtcNow()));

        Assert.Equal("name", exception.Field);
        Assert.Equal("Groceries", list.Name);
    }

    [Fact]
    public void Rename_Inbox_ThrowsConflictExceptionWithSpecMessage()
    {
        var inbox = TaskList.CreateInbox(UserId, _time.GetUtcNow());
        var updatedAt = inbox.UpdatedAt;
        _time.Advance(TimeSpan.FromMinutes(5));

        var exception = Assert.Throws<ConflictException>(() => inbox.Rename("Other", _time.GetUtcNow()));

        Assert.Equal("The Inbox list cannot be renamed.", exception.Message);
        Assert.Equal("Inbox", inbox.Name);
        Assert.Equal(updatedAt, inbox.UpdatedAt);
    }

    [Fact]
    public void EnsureCanBeDeleted_Inbox_ThrowsConflictExceptionWithSpecMessage()
    {
        var inbox = TaskList.CreateInbox(UserId, _time.GetUtcNow());

        var exception = Assert.Throws<ConflictException>(inbox.EnsureCanBeDeleted);

        Assert.Equal("The Inbox list cannot be deleted.", exception.Message);
    }

    [Fact]
    public void EnsureCanBeDeleted_RegularList_DoesNotThrow()
    {
        var list = TaskList.Create(UserId, "Groceries", _time.GetUtcNow());

        var exception = Record.Exception(list.EnsureCanBeDeleted);

        Assert.Null(exception);
    }
}
