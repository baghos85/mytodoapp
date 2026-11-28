using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Domain.UnitTests.Common;

namespace MyTodoApp.Domain.UnitTests.Tasks;

public sealed class TodoTaskTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly Guid ListId = Guid.CreateVersion7();
    private readonly FixedTimeProvider _time = new();

    [Fact]
    public void Create_ValidInput_SetsPropertiesAndOpenState()
    {
        var dueDate = new DateOnly(2026, 12, 1);

        var task = TodoTask.Create(UserId, ListId, "Buy milk", "2 litres", dueDate, TaskPriority.High, _time.GetUtcNow());

        Assert.Equal(7, task.Id.Version);
        Assert.Equal(UserId, task.UserId);
        Assert.Equal(ListId, task.ListId);
        Assert.Equal("Buy milk", task.Title);
        Assert.Equal("2 litres", task.Notes);
        Assert.Equal(dueDate, task.DueDate);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.False(task.IsCompleted);
        Assert.Null(task.CompletedAt);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.CreatedAt);
        Assert.Equal(task.CreatedAt, task.UpdatedAt);
        Assert.Equal(DateTimeKind.Utc, task.CreatedAt.Kind);
    }

    [Fact]
    public void TaskPriority_Values_MatchSpec()
    {
        Assert.Equal(1, (int)TaskPriority.Low);
        Assert.Equal(2, (int)TaskPriority.Medium);
        Assert.Equal(3, (int)TaskPriority.High);
    }

    [Fact]
    public void Create_TitleWithSurroundingWhitespace_IsTrimmed()
    {
        var task = CreateTask(title: "  Buy milk \n");

        Assert.Equal("Buy milk", task.Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Create_BlankTitle_ThrowsDomainValidationException(string? title)
    {
        var exception = Assert.Throws<DomainValidationException>(() => CreateTask(title: title!));

        Assert.Equal("title", exception.Field);
    }

    [Fact]
    public void Create_TitleTooLong_ThrowsDomainValidationException()
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => CreateTask(title: new string('a', TodoTask.TitleMaxLength + 1)));

        Assert.Equal("title", exception.Field);
    }

    [Fact]
    public void Create_TitleAtMaxLength_Succeeds()
    {
        var title = new string('a', TodoTask.TitleMaxLength);

        Assert.Equal(title, CreateTask(title: title).Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Create_BlankNotes_StoresNull(string? notes)
    {
        var task = CreateTask(notes: notes);

        Assert.Null(task.Notes);
    }

    [Fact]
    public void Create_NotesWithSurroundingWhitespace_IsTrimmed()
    {
        var task = CreateTask(notes: "  remember the receipt  ");

        Assert.Equal("remember the receipt", task.Notes);
    }

    [Fact]
    public void Create_NotesTooLong_ThrowsDomainValidationException()
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => CreateTask(notes: new string('n', TodoTask.NotesMaxLength + 1)));

        Assert.Equal("notes", exception.Field);
    }

    [Theory]
    [InlineData(2000, 1, 1)]
    [InlineData(2099, 12, 31)]
    public void Create_DueDateAtRangeBoundary_Succeeds(int year, int month, int day)
    {
        var dueDate = new DateOnly(year, month, day);

        Assert.Equal(dueDate, CreateTask(dueDate: dueDate).DueDate);
    }

    [Theory]
    [InlineData(1999, 12, 31)]
    [InlineData(2100, 1, 1)]
    public void Create_DueDateOutOfRange_ThrowsDomainValidationException(int year, int month, int day)
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => CreateTask(dueDate: new DateOnly(year, month, day)));

        Assert.Equal("dueDate", exception.Field);
    }

    [Fact]
    public void Create_NoDueDate_StoresNull()
    {
        Assert.Null(CreateTask(dueDate: null).DueDate);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Create_UndefinedPriority_ThrowsDomainValidationException(int priority)
    {
        var exception = Assert.Throws<DomainValidationException>(() => CreateTask(priority: (TaskPriority)priority));

        Assert.Equal("priority", exception.Field);
    }

    [Fact]
    public void Complete_OpenTask_SetsCompletedAtAndUpdatedAt()
    {
        var task = CreateTask();
        _time.Advance(TimeSpan.FromMinutes(10));

        task.Complete(_time.GetUtcNow());

        Assert.True(task.IsCompleted);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.CompletedAt);
        Assert.Equal(DateTimeKind.Utc, task.CompletedAt!.Value.Kind);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.UpdatedAt);
    }

    [Fact]
    public void Complete_AlreadyCompleted_KeepsFirstCompletedAtAndUpdatedAt()
    {
        var task = CreateTask();
        _time.Advance(TimeSpan.FromMinutes(10));
        task.Complete(_time.GetUtcNow());
        var completedAt = task.CompletedAt;
        var updatedAt = task.UpdatedAt;
        _time.Advance(TimeSpan.FromMinutes(10));

        task.Complete(_time.GetUtcNow());

        Assert.True(task.IsCompleted);
        Assert.Equal(completedAt, task.CompletedAt);
        Assert.Equal(updatedAt, task.UpdatedAt);
    }

    [Fact]
    public void Uncomplete_CompletedTask_ClearsCompletedAtAndChangesUpdatedAt()
    {
        var task = CreateTask();
        task.Complete(_time.GetUtcNow());
        _time.Advance(TimeSpan.FromMinutes(10));

        task.Uncomplete(_time.GetUtcNow());

        Assert.False(task.IsCompleted);
        Assert.Null(task.CompletedAt);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.UpdatedAt);
    }

    [Fact]
    public void Uncomplete_OpenTask_ChangesNothing()
    {
        var task = CreateTask();
        var updatedAt = task.UpdatedAt;
        _time.Advance(TimeSpan.FromMinutes(10));

        task.Uncomplete(_time.GetUtcNow());

        Assert.False(task.IsCompleted);
        Assert.Null(task.CompletedAt);
        Assert.Equal(updatedAt, task.UpdatedAt);
    }

    [Fact]
    public void MoveTo_OtherList_ChangesListIdAndUpdatedAt()
    {
        var task = CreateTask();
        var otherListId = Guid.CreateVersion7();
        _time.Advance(TimeSpan.FromMinutes(10));

        task.MoveTo(otherListId, _time.GetUtcNow());

        Assert.Equal(otherListId, task.ListId);
        Assert.Equal(UserId, task.UserId);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.UpdatedAt);
    }

    [Fact]
    public void MoveTo_SameList_ChangesNothing()
    {
        var task = CreateTask();
        var updatedAt = task.UpdatedAt;
        _time.Advance(TimeSpan.FromMinutes(10));

        task.MoveTo(ListId, _time.GetUtcNow());

        Assert.Equal(ListId, task.ListId);
        Assert.Equal(updatedAt, task.UpdatedAt);
    }

    private TodoTask CreateTask(
        string title = "Buy milk",
        string? notes = null,
        DateOnly? dueDate = null,
        TaskPriority priority = TaskPriority.Medium) =>
        TodoTask.Create(UserId, ListId, title, notes, dueDate, priority, _time.GetUtcNow());
}
