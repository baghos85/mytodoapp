using MyTodoApp.Domain.Common;

namespace MyTodoApp.Domain.Tasks;

/// <summary>
/// A task (SPEC 3.3). Always belongs to a list (<see cref="ListId"/>, ADR-012) and carries its owner
/// (<see cref="UserId"/>, denormalised, ADR-015): callers must keep it equal to the list's <c>UserId</c>.
/// <see cref="CompletedAt"/> is set only by <see cref="Complete"/> and cleared only by <see cref="Uncomplete"/>.
/// <see cref="DueTime"/> and <see cref="DurationMinutes"/> are local wall-clock values like the due date (ADR-037):
/// a time needs a due date, and a duration needs a time.
/// </summary>
public sealed class TodoTask
{
    public const int TitleMaxLength = 200;
    public const int NotesMaxLength = 2000;
    public static readonly DateOnly MinDueDate = new(2000, 1, 1);
    public static readonly DateOnly MaxDueDate = new(2099, 12, 31);
    public const int MinDurationMinutes = 5;
    public const int MaxDurationMinutes = 1440;

    public const string DueTimeFormatMessage = "The time must be HH:mm (24-hour).";
    public const string DueTimeNeedsDateMessage = "A time needs a due date.";
    public const string DurationNeedsTimeMessage = "A duration needs a time.";
    public const string DurationRangeMessage = "The duration must be between 5 minutes and 24 hours.";

    // Used by EF Core when materialising; it sets the properties through their private setters.
    private TodoTask() => Title = string.Empty;

    private TodoTask(
        Guid userId,
        Guid listId,
        string title,
        string? notes,
        DateOnly? dueDate,
        TimeOnly? dueTime,
        int? durationMinutes,
        TaskPriority priority,
        DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        ListId = listId;
        Title = title;
        Notes = notes;
        DueDate = dueDate;
        DueTime = dueTime;
        DurationMinutes = durationMinutes;
        Priority = priority;
        CreatedAt = now.UtcDateTime;
        UpdatedAt = CreatedAt;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid ListId { get; private set; }

    public string Title { get; private set; }

    public string? Notes { get; private set; }

    public DateOnly? DueDate { get; private set; }

    /// <summary>Local wall-clock time on <see cref="DueDate"/>, whole minutes; no time zone is stored (ADR-037).</summary>
    public TimeOnly? DueTime { get; private set; }

    /// <summary>Length of the time block in minutes (<see cref="MinDurationMinutes"/>..<see cref="MaxDurationMinutes"/>).</summary>
    public int? DurationMinutes { get; private set; }

    public TaskPriority Priority { get; private set; }

    public bool IsCompleted { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    /// <summary>
    /// Creates an open task. The title is trimmed; blank notes become <c>null</c>. <paramref name="dueTime"/> and
    /// <paramref name="durationMinutes"/> come last and are optional so that callers without times (e.g. batch creation,
    /// SPEC 12 Q10) need no change.
    /// </summary>
    /// <exception cref="DomainValidationException">
    /// Blank or too long title, too long notes, due date outside <see cref="MinDueDate"/>..<see cref="MaxDueDate"/>,
    /// an undefined priority, or an invalid time or duration (see <see cref="ValidTimeAndDuration"/>).
    /// </exception>
    public static TodoTask Create(
        Guid userId,
        Guid listId,
        string title,
        string? notes,
        DateOnly? dueDate,
        TaskPriority priority,
        DateTimeOffset now,
        TimeOnly? dueTime = null,
        int? durationMinutes = null)
    {
        var validTitle = Text.Required(title, TitleMaxLength, "title");
        var validNotes = Text.Optional(notes, NotesMaxLength, "notes");
        var validDueDate = ValidDueDate(dueDate);
        var validPriority = ValidPriority(priority);
        ValidTimeAndDuration(validDueDate, dueTime, durationMinutes);

        return new(userId, listId, validTitle, validNotes, validDueDate, dueTime, durationMinutes, validPriority, now);
    }

    /// <summary>
    /// Replaces the editable fields (SPEC 4.6 endpoint 13) with the same rules as <see cref="Create"/>; the completion
    /// state is not changed. Moving to another list is <see cref="MoveTo"/>. Nothing changes if validation fails.
    /// <para>
    /// <paramref name="dueTime"/> and <paramref name="durationMinutes"/> may be missing (<see cref="Optional{T}.Missing"/>,
    /// the default): a missing one keeps the stored value, except that a clear cascades to missing dependent fields
    /// (SPEC 4.6 (13)): no due date clears a missing time, and no time clears a missing duration. Given values always
    /// win and are validated, so no due date with a given time is an error, never a silent clear.
    /// </para>
    /// </summary>
    /// <exception cref="DomainValidationException">As for <see cref="Create"/>.</exception>
    public void Update(
        string title,
        string? notes,
        DateOnly? dueDate,
        TaskPriority priority,
        DateTimeOffset now,
        Optional<TimeOnly?> dueTime = default,
        Optional<int?> durationMinutes = default)
    {
        var validTitle = Text.Required(title, TitleMaxLength, "title");
        var validNotes = Text.Optional(notes, NotesMaxLength, "notes");
        var validDueDate = ValidDueDate(dueDate);
        var validPriority = ValidPriority(priority);
        var newDueTime = dueTime.GetValueOrDefault(validDueDate is null ? null : DueTime);
        var newDuration = durationMinutes.GetValueOrDefault(newDueTime is null ? null : DurationMinutes);
        ValidTimeAndDuration(validDueDate, newDueTime, newDuration);

        Title = validTitle;
        Notes = validNotes;
        DueDate = validDueDate;
        DueTime = newDueTime;
        DurationMinutes = newDuration;
        Priority = validPriority;
        UpdatedAt = now.UtcDateTime;
    }

    /// <summary>Marks the task completed. Idempotent: completing a completed task changes nothing.</summary>
    public void Complete(DateTimeOffset now)
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        CompletedAt = now.UtcDateTime;
        UpdatedAt = CompletedAt.Value;
    }

    /// <summary>Marks the task open again and clears <see cref="CompletedAt"/>. Idempotent.</summary>
    public void Uncomplete(DateTimeOffset now)
    {
        if (!IsCompleted)
        {
            return;
        }

        IsCompleted = false;
        CompletedAt = null;
        UpdatedAt = now.UtcDateTime;
    }

    /// <summary>
    /// Moves the task to another list. The handler checks that the list exists and belongs to the task's owner.
    /// </summary>
    public void MoveTo(Guid listId, DateTimeOffset now)
    {
        if (listId == ListId)
        {
            return;
        }

        ListId = listId;
        UpdatedAt = now.UtcDateTime;
    }

    private static DateOnly? ValidDueDate(DateOnly? dueDate)
    {
        if (dueDate is { } date && (date < MinDueDate || date > MaxDueDate))
        {
            throw new DomainValidationException(
                "dueDate", $"The due date must be between {MinDueDate:yyyy-MM-dd} and {MaxDueDate:yyyy-MM-dd}.");
        }

        return dueDate;
    }

    /// <summary>
    /// A time must be whole minutes and needs a due date; a duration needs a time and must be
    /// <see cref="MinDurationMinutes"/>..<see cref="MaxDurationMinutes"/> (SPEC 5.5). Errors are keyed
    /// <c>dueTime</c> / <c>durationMinutes</c>.
    /// </summary>
    private static void ValidTimeAndDuration(DateOnly? dueDate, TimeOnly? dueTime, int? durationMinutes)
    {
        if (dueTime is { } time)
        {
            if (time.Ticks % TimeSpan.TicksPerMinute != 0)
            {
                throw new DomainValidationException("dueTime", DueTimeFormatMessage);
            }

            if (dueDate is null)
            {
                throw new DomainValidationException("dueTime", DueTimeNeedsDateMessage);
            }
        }

        if (durationMinutes is { } duration)
        {
            if (dueTime is null)
            {
                throw new DomainValidationException("durationMinutes", DurationNeedsTimeMessage);
            }

            if (duration < MinDurationMinutes || duration > MaxDurationMinutes)
            {
                throw new DomainValidationException("durationMinutes", DurationRangeMessage);
            }
        }
    }

    private static TaskPriority ValidPriority(TaskPriority priority) =>
        Enum.IsDefined(priority)
            ? priority
            : throw new DomainValidationException("priority", "The priority must be low, medium or high.");
}
