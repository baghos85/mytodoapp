using System.Linq.Expressions;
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
    /// retry the whole operation, with an empty change tracker, so it must load what it needs itself).
    /// If it loses a race with a concurrent write (a row it loaded was changed or deleted, or a row was added that still
    /// references what it deletes), everything is rolled back and it throws
    /// <see cref="Domain.Common.ConflictException"/> (<c>409</c>). It is deliberately not retried: the user confirmed
    /// deleting what they saw, not what another device added since (ADR-029).
    /// </summary>
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the tasks of <paramref name="userId"/> that match <paramref name="filter"/> without loading them: reads
    /// their ids, then one <c>DELETE ... WHERE Id = @id</c> per task (batched), so only those rows are locked (ADR-029;
    /// set-based deletes can be planned as scans that wait for other users' rows). The owner filter is always applied.
    /// Only inside <see cref="ExecuteInTransactionAsync"/>; a task deleted meanwhile is a lost race there.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called outside a transaction.</exception>
    Task DeleteTasksAsync(
        Guid userId,
        Expression<Func<TodoTask, bool>> filter,
        CancellationToken cancellationToken);
}
