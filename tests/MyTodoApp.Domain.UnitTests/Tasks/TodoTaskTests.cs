using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Domain.UnitTests.Common;

namespace MyTodoApp.Domain.UnitTests.Tasks;

public sealed class TodoTaskTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly Guid ListId = Guid.CreateVersion7();
    private static readonly DateOnly Date = new(2026, 12, 15);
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

    [Fact]
    public void Update_ValidInput_ReplacesFieldsAndUpdatedAtOnly()
    {
        var task = CreateTask(notes: "old", dueDate: new DateOnly(2026, 12, 1));
        var createdAt = task.CreatedAt;
        _time.Advance(TimeSpan.FromMinutes(10));

        task.Update("  New title ", "  new notes ", new DateOnly(2027, 1, 2), TaskPriority.Low, _time.GetUtcNow());

        Assert.Equal("New title", task.Title);
        Assert.Equal("new notes", task.Notes);
        Assert.Equal(new DateOnly(2027, 1, 2), task.DueDate);
        Assert.Equal(TaskPriority.Low, task.Priority);
        Assert.Equal(ListId, task.ListId);
        Assert.Equal(UserId, task.UserId);
        Assert.Equal(createdAt, task.CreatedAt);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.UpdatedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Update_NullOrBlankNotesAndNullDueDate_ClearsThem(string? notes)
    {
        var task = CreateTask(notes: "old", dueDate: new DateOnly(2026, 12, 1));

        task.Update("Buy milk", notes, null, TaskPriority.Medium, _time.GetUtcNow());

        Assert.Null(task.Notes);
        Assert.Null(task.DueDate);
    }

    [Fact]
    public void Update_CompletedTask_KeepsCompletionState()
    {
        var task = CreateTask();
        task.Complete(_time.GetUtcNow());
        var completedAt = task.CompletedAt;
        _time.Advance(TimeSpan.FromMinutes(10));

        task.Update("Renamed", null, null, TaskPriority.High, _time.GetUtcNow());

        Assert.True(task.IsCompleted);
        Assert.Equal(completedAt, task.CompletedAt);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, task.UpdatedAt);
    }

    public static TheoryData<string?, string?, DateOnly?, int, string> InvalidUpdates => new()
    {
        { "  ", null, null, 2, "title" },
        { new string('a', TodoTask.TitleMaxLength + 1), null, null, 2, "title" },
        { "Ok", new string('n', TodoTask.NotesMaxLength + 1), null, 2, "notes" },
        { "Ok", null, new DateOnly(1999, 12, 31), 2, "dueDate" },
        { "Ok", null, new DateOnly(2100, 1, 1), 2, "dueDate" },
        { "Ok", null, null, 0, "priority" },
        { "Ok", null, null, 4, "priority" },
    };

    [Theory]
    [MemberData(nameof(InvalidUpdates))]
    public void Update_InvalidInput_ThrowsForFieldAndChangesNothing(
        string? title, string? notes, DateOnly? dueDate, int priority, string field)
    {
        var task = CreateTask(title: "Buy milk", notes: "keep", dueDate: new DateOnly(2026, 12, 1));
        var updatedAt = task.UpdatedAt;
        _time.Advance(TimeSpan.FromMinutes(10));

        var exception = Assert.Throws<DomainValidationException>(
            () => task.Update(title!, notes, dueDate, (TaskPriority)priority, _time.GetUtcNow()));

        Assert.Equal(field, exception.Field);
        Assert.Equal("Buy milk", task.Title);
        Assert.Equal("keep", task.Notes);
        Assert.Equal(new DateOnly(2026, 12, 1), task.DueDate);
        Assert.Equal(TaskPriority.Medium, task.Priority);
        Assert.Equal(updatedAt, task.UpdatedAt);
    }

    [Fact]
    public void Create_TimeAndDuration_SetsThem()
    {
        var task = CreateTask(dueDate: Date, dueTime: new TimeOnly(9, 30), durationMinutes: 60);

        Assert.Equal(new TimeOnly(9, 30), task.DueTime);
        Assert.Equal(60, task.DurationMinutes);
    }

    [Fact]
    public void Create_TimeWithoutDuration_StoresNullDuration()
    {
        var task = CreateTask(dueDate: Date, dueTime: new TimeOnly(23, 59));

        Assert.Equal(new TimeOnly(23, 59), task.DueTime);
        Assert.Null(task.DurationMinutes);
    }

    [Fact]
    public void Create_NoTime_StoresNulls()
    {
        var task = CreateTask(dueDate: Date);

        Assert.Null(task.DueTime);
        Assert.Null(task.DurationMinutes);
    }

    [Theory]
    [InlineData(TodoTask.MinDurationMinutes)]
    [InlineData(TodoTask.MaxDurationMinutes)]
    public void Create_DurationAtRangeBoundary_Succeeds(int minutes)
    {
        Assert.Equal(minutes, CreateTask(dueDate: Date, dueTime: new TimeOnly(0, 0), durationMinutes: minutes).DurationMinutes);
    }

    public static TheoryData<DateOnly?, TimeOnly?, int?, string, string> InvalidTimes => new()
    {
        { null, new TimeOnly(9, 30), null, "dueTime", "A time needs a due date." },
        { Date, null, 30, "durationMinutes", "A duration needs a time." },
        { null, null, 30, "durationMinutes", "A duration needs a time." },
        { Date, new TimeOnly(9, 30), 4, "durationMinutes", "The duration must be between 5 minutes and 24 hours." },
        { Date, new TimeOnly(9, 30), 1441, "durationMinutes", "The duration must be between 5 minutes and 24 hours." },
        { Date, new TimeOnly(9, 30), 0, "durationMinutes", "The duration must be between 5 minutes and 24 hours." },
        { Date, new TimeOnly(9, 30), -30, "durationMinutes", "The duration must be between 5 minutes and 24 hours." },
        { Date, new TimeOnly(9, 30, 15), null, "dueTime", "The time must be HH:mm (24-hour)." },
        { Date, new TimeOnly(9, 30, 0, 1), null, "dueTime", "The time must be HH:mm (24-hour)." },
    };

    [Theory]
    [MemberData(nameof(InvalidTimes))]
    public void Create_InvalidTimeOrDuration_ThrowsForField(
        DateOnly? dueDate, TimeOnly? dueTime, int? durationMinutes, string field, string message)
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => CreateTask(dueDate: dueDate, dueTime: dueTime, durationMinutes: durationMinutes));

        Assert.Equal(field, exception.Field);
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public void Update_TimeAndDurationMissing_KeepsThem()
    {
        var task = CreateTimedTask();

        task.Update("Renamed", null, new DateOnly(2027, 1, 2), TaskPriority.High, _time.GetUtcNow());

        Assert.Equal(new DateOnly(2027, 1, 2), task.DueDate);
        Assert.Equal(new TimeOnly(9, 30), task.DueTime);
        Assert.Equal(60, task.DurationMinutes);
    }

    [Fact]
    public void Update_NewTimeAndDuration_ReplacesThem()
    {
        var task = CreateTimedTask();

        task.Update(
            "Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), Optional<TimeOnly?>.Of(new TimeOnly(14, 0)), Optional<int?>.Of(15));

        Assert.Equal(new TimeOnly(14, 0), task.DueTime);
        Assert.Equal(15, task.DurationMinutes);
    }

    [Fact]
    public void Update_NewTimeDurationMissing_KeepsDuration()
    {
        var task = CreateTimedTask();

        task.Update("Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), Optional<TimeOnly?>.Of(new TimeOnly(14, 0)));

        Assert.Equal(new TimeOnly(14, 0), task.DueTime);
        Assert.Equal(60, task.DurationMinutes);
    }

    [Fact]
    public void Update_NullDurationTimeMissing_ClearsDurationOnly()
    {
        var task = CreateTimedTask();

        task.Update("Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), durationMinutes: Optional<int?>.Of(null));

        Assert.Equal(new TimeOnly(9, 30), task.DueTime);
        Assert.Null(task.DurationMinutes);
    }

    [Fact]
    public void Update_NullDueDateTimeAndDurationMissing_CascadesAndClearsAll()
    {
        var task = CreateTimedTask();

        task.Update("Task", null, null, TaskPriority.Medium, _time.GetUtcNow());

        Assert.Null(task.DueDate);
        Assert.Null(task.DueTime);
        Assert.Null(task.DurationMinutes);
    }

    [Fact]
    public void Update_NullTimeDurationMissing_CascadesAndClearsDuration()
    {
        var task = CreateTimedTask();

        task.Update("Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), Optional<TimeOnly?>.Of(null));

        Assert.Equal(Date, task.DueDate);
        Assert.Null(task.DueTime);
        Assert.Null(task.DurationMinutes);
    }

    [Fact]
    public void Update_NullDueDateNewTimeGiven_ThrowsForDueTimeAndChangesNothing()
    {
        var task = CreateTimedTask();

        var exception = Assert.Throws<DomainValidationException>(
            () => task.Update("Task", null, null, TaskPriority.Medium, _time.GetUtcNow(), Optional<TimeOnly?>.Of(new TimeOnly(10, 0))));

        Assert.Equal("dueTime", exception.Field);
        Assert.Equal("A time needs a due date.", exception.Message);
        AssertUnchangedTimedTask(task);
    }

    [Fact]
    public void Update_NullTimeDurationGiven_ThrowsForDurationAndChangesNothing()
    {
        var task = CreateTimedTask();

        var exception = Assert.Throws<DomainValidationException>(
            () => task.Update(
                "Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), Optional<TimeOnly?>.Of(null), Optional<int?>.Of(30)));

        Assert.Equal("durationMinutes", exception.Field);
        AssertUnchangedTimedTask(task);
    }

    [Fact]
    public void Update_DurationOutOfRange_ThrowsForDurationAndChangesNothing()
    {
        var task = CreateTimedTask();

        var exception = Assert.Throws<DomainValidationException>(
            () => task.Update("Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), durationMinutes: Optional<int?>.Of(1441)));

        Assert.Equal("durationMinutes", exception.Field);
        AssertUnchangedTimedTask(task);
    }

    [Fact]
    public void Update_DurationGivenOnUntimedTask_ThrowsForDuration()
    {
        var task = CreateTask(dueDate: Date);

        var exception = Assert.Throws<DomainValidationException>(
            () => task.Update("Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), durationMinutes: Optional<int?>.Of(30)));

        Assert.Equal("durationMinutes", exception.Field);
        Assert.Null(task.DurationMinutes);
    }

    [Fact]
    public void Update_TimeGivenOnUndatedTaskWithNewDate_SetsDateAndTime()
    {
        var task = CreateTask();

        task.Update("Task", null, Date, TaskPriority.Medium, _time.GetUtcNow(), Optional<TimeOnly?>.Of(new TimeOnly(8, 0)), Optional<int?>.Of(45));

        Assert.Equal(Date, task.DueDate);
        Assert.Equal(new TimeOnly(8, 0), task.DueTime);
        Assert.Equal(45, task.DurationMinutes);
    }

    [Fact]
    public void TaskNotFoundException_Created_IsNotFoundWithGenericMessage()
    {
        var exception = new TaskNotFoundException();

        Assert.IsAssignableFrom<NotFoundException>(exception);
        Assert.Equal("Task not found.", exception.Message);
    }

    private TodoTask CreateTask(
        string title = "Buy milk",
        string? notes = null,
        DateOnly? dueDate = null,
        TaskPriority priority = TaskPriority.Medium,
        TimeOnly? dueTime = null,
        int? durationMinutes = null) =>
        TodoTask.Create(UserId, ListId, title, notes, dueDate, priority, _time.GetUtcNow(), dueTime, durationMinutes);

    /// <summary>A task due <see cref="Date"/> at 09:30 for 60 minutes.</summary>
    private TodoTask CreateTimedTask() =>
        CreateTask(title: "Task", dueDate: Date, dueTime: new TimeOnly(9, 30), durationMinutes: 60);

    private static void AssertUnchangedTimedTask(TodoTask task)
    {
        Assert.Equal(Date, task.DueDate);
        Assert.Equal(new TimeOnly(9, 30), task.DueTime);
        Assert.Equal(60, task.DurationMinutes);
    }
}
