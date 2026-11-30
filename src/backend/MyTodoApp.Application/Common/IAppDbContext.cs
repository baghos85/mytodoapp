using Microsoft.EntityFrameworkCore;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.Common;

/// <summary>
/// The application's view of the database (ADR-021), implemented by Infrastructure's <c>AppDbContext</c>.
/// Every query must filter by the current user's id (no global query filters). Users are reached only through
/// <c>IIdentityService</c>.
/// </summary>
public interface IAppDbContext
{
    DbSet<TaskList> TaskLists { get; }

    DbSet<TodoTask> Tasks { get; }

    /// <summary>
    /// Saves all changes in one transaction. A unique index violation (e.g. a concurrent duplicate list name)
    /// throws <see cref="Domain.Common.ConflictException"/>.
    /// </summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="operation"/> in one transaction, inside the execution strategy (transient SQL errors
    /// retry the whole operation). The change tracker is cleared before every attempt, so the operation loads what
    /// it needs itself. If it loses a race with a concurrent write by the same user (a row it loaded was changed or
    /// deleted, or a row was added that still references what it deletes), it is rolled back and run once more with
    /// a fresh load; if that fails too, throws <see cref="Domain.Common.ConflictException"/> (<c>409</c>).
    /// Exceptions thrown by the operation itself (e.g. not found) propagate unchanged.
    /// </summary>
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the given tasks without loading them, one <c>DELETE ... WHERE Id = @id</c> per task (batched), so only
    /// those rows are locked (ADR-029). A set-based delete (by owner, or with <c>Id IN (...)</c>) can be planned as a
    /// table scan that waits for other users' locked rows. Get <paramref name="taskIds"/> from a query filtered by the
    /// current user, in the same <see cref="ExecuteInTransactionAsync"/>; a task deleted meanwhile is a lost race there.
    /// </summary>
    Task DeleteTasksByIdAsync(IReadOnlyCollection<Guid> taskIds, CancellationToken cancellationToken);
}
