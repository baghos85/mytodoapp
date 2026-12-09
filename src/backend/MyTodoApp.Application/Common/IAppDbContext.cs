using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MyTodoApp.Domain.Assistant;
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

    DbSet<AssistantTurn> AssistantTurns { get; }

    DbSet<AssistantUsage> AssistantUsage { get; }

    DbSet<AssistantAppUsage> AssistantAppUsage { get; }

    /// <summary>
    /// Saves all changes in one transaction. A unique index violation (e.g. a concurrent duplicate list name)
    /// throws <see cref="Domain.Common.ConflictException"/>. Outside <see cref="ExecuteInTransactionAsync"/>, if the row
    /// that fails is a task or list that was deleted meanwhile, or a task whose (target) list was, it throws
    /// <see cref="TaskNotFoundException"/> or <see cref="TaskListNotFoundException"/> (<c>404</c>, #80); if it is a new
    /// list, assistant turn or usage row whose owner's account no longer exists, <see cref="Domain.Common.AccountNotFoundException"/> (<c>401</c>, #83).
    /// Meant for single-row writes; a write of several tasks or lists belongs in <see cref="ExecuteInTransactionAsync"/>.
    /// </summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="operation"/> in one transaction, inside the execution strategy (transient SQL errors
    /// retry the whole operation, with an empty change tracker, so it must load what it needs itself).
    /// If it loses a race with a concurrent write (after it read the rows, one was deleted, a row was added that still
    /// references what it deletes, or the user row was changed), everything is rolled back and it throws
    /// <see cref="Domain.Common.ConflictException"/> (<c>409</c>). It is deliberately not retried (ADR-029).
    /// Not detected, because lists and tasks have no concurrency token: a task edited or moved to another list, a list
    /// renamed. Those rows are still deleted.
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
