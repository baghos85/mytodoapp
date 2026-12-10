using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.TaskLists;

namespace MyTodoApp.Infrastructure.Persistence;

/// <summary>
/// The single <see cref="DbContext"/> (SPEC 10.4): Identity users (no role tables), <c>TaskLists</c>, <c>Tasks</c>
/// and the Data Protection key ring (<c>DataProtectionKeys</c>, ADR-020).
/// <list type="bullet">
/// <item>Saving a newly added <see cref="User"/> also adds its Inbox, in the same <c>SaveChanges</c> (ADR-012).</item>
/// <item>A unique index violation (SQL errors 2601/2627) becomes a <see cref="ConflictException"/>.</item>
/// <item>Outside a transaction, saving a task or list that was deleted meanwhile becomes a
/// <see cref="NotFoundException"/> (#80), adding a list to a deleted account an <see cref="AccountNotFoundException"/>
/// (#83).</item>
/// <item><see cref="ExecuteInTransactionAsync"/>: one transaction; a lost race is a <c>409</c>.</item>
/// </list>
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider timeProvider)
    : IdentityUserContext<User, Guid>(options), IAppDbContext, IDataProtectionKeyContext
{
    public const string DuplicateListNameMessage = TaskList.DuplicateNameMessage;
    public const string DuplicateInboxMessage = "This user already has an Inbox list.";
    public const string UniqueViolationMessage = "The change conflicts with existing data.";
    public const string ConcurrentChangeMessage = "This changed on another device. Please check and try again.";
    public const string AlreadySentMessage = SendMessageHandler.AlreadySentMessage;
    public const string StillAnsweringMessage = SendMessageHandler.StillAnsweringMessage;

    /// <summary>SQL Server error 547: a foreign key or check constraint was violated.</summary>
    private const int ConstraintViolation = 547;

    // Keeps the change tracker small; EF splits each chunk into its own command batches.
    private const int DeleteChunkSize = 500;

    public DbSet<TaskList> TaskLists => Set<TaskList>();

    public DbSet<TodoTask> Tasks => Set<TodoTask>();

    public DbSet<AssistantTurn> AssistantTurns => Set<AssistantTurn>();

    public DbSet<AssistantUsage> AssistantUsage => Set<AssistantUsage>();

    public DbSet<AssistantAppUsage> AssistantAppUsage => Set<AssistantAppUsage>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AddInboxForNewUsers();
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (DbUpdateException exception) when (IsUniqueIndexViolation(exception, out var sqlException))
        {
            throw ToConflict(sqlException);
        }
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        AddInboxForNewUsers();
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueIndexViolation(exception, out var sqlException))
        {
            throw ToConflict(sqlException);
        }
        catch (DbUpdateException exception) when (ToDeletedMeanwhile(exception) is { } deletedMeanwhile)
        {
            throw deletedMeanwhile;
        }
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            await Database.CreateExecutionStrategy().ExecuteAsync(
                operation,
                async (_, op, token) =>
                {
                    // An attempt after a transient error must not see entities tracked by the failed one.
                    ChangeTracker.Clear();
                    await using var transaction = await Database.BeginTransactionAsync(token);
                    await op(token);
                    await transaction.CommitAsync(token);
                    return true;
                },
                verifySucceeded: null,
                cancellationToken);
        }
        catch (DbUpdateException exception) when (IsLostRace(exception))
        {
            // Already rolled back (transaction disposed). The cause is logged by the API's exception handler.
            throw new ConflictException(ConcurrentChangeMessage, exception);
        }
    }

    public async Task DeleteTasksAsync(
        Guid userId,
        Expression<Func<TodoTask, bool>> filter,
        CancellationToken cancellationToken)
    {
        if (Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException($"{nameof(DeleteTasksAsync)} needs a transaction.");
        }

        var taskIds = await Tasks.Where(t => t.UserId == userId)
            .Where(filter)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);
        foreach (var chunk in taskIds.Chunk(DeleteChunkSize))
        {
            foreach (var id in chunk)
            {
                // A stub with only the key, created through EF's private constructor: a delete needs nothing else.
                var entry = Entry((TodoTask)Activator.CreateInstance(typeof(TodoTask), nonPublic: true)!);
                entry.Property(t => t.Id).CurrentValue = id;
                entry.State = EntityState.Deleted;
            }

            await SaveChangesAsync(cancellationToken);
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Identity's tables keep their default names (AspNetUsers, AspNetUserClaims, ...).
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Applies to DateTime? too.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateOnly>().HaveColumnType("date");
        configurationBuilder.Properties<TaskPriority>().HaveConversion<int>();
    }

    /// <summary>
    /// <c>UserManager.CreateAsync</c> saves once, so user and Inbox are inserted in one transaction. Skips users
    /// that already have a pending Inbox (e.g. when a failed save is retried on the same context).
    /// </summary>
    private void AddInboxForNewUsers()
    {
        var newUserIds = ChangeTracker.Entries<User>()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity.Id)
            .ToList();
        if (newUserIds.Count == 0)
        {
            return;
        }

        var pendingInboxOwners = ChangeTracker.Entries<TaskList>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.IsDefault)
            .Select(entry => entry.Entity.UserId)
            .ToHashSet();
        var now = timeProvider.GetUtcNow();

        foreach (var userId in newUserIds.Where(id => !pendingInboxOwners.Contains(id)))
        {
            TaskLists.Add(TaskList.CreateInbox(userId, now));
        }
    }

    /// <summary>
    /// A row to delete was deleted meanwhile (0 rows affected; for the user, also changed: only users have a concurrency
    /// token), or is still referenced through one of our foreign keys (SQL error 547), e.g. by a task added meanwhile.
    /// Not detected: a changed list or task, including a task moved to another list. Any other 547 is a bug (<c>500</c>).
    /// </summary>
    private bool IsLostRace(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException || ViolatesOurForeignKey(exception);

    /// <summary>
    /// The save lost against a delete on another device: the row of the failing command, a task or list, is gone (0 rows
    /// affected; neither has a concurrency token), or the list a task is saved to is gone (SQL error 547; the owner's
    /// foreign key too, because an account is deleted together with its lists), or the account a list is added to is gone
    /// (547; a new list's only foreign key is its owner). Not inside a transaction: there it is a lost race
    /// (<see cref="ExecuteInTransactionAsync"/>). The cause is logged by the API's exception handler.
    /// <c>Entries</c> holds the failing command's rows, not all rows of the save: a bulk update or delete can have one
    /// entry too. Every save outside a transaction has one row today; a multi-row write belongs in
    /// <see cref="ExecuteInTransactionAsync"/> (<c>409</c>).
    /// </summary>
    private DomainException? ToDeletedMeanwhile(DbUpdateException exception)
    {
        if (Database.CurrentTransaction is not null || exception.Entries is not [var entry])
        {
            return null;
        }

        return (exception, entry.Entity) switch
        {
            (DbUpdateConcurrencyException, TodoTask) => new TaskNotFoundException(exception),
            (DbUpdateConcurrencyException, TaskList) => new TaskListNotFoundException(exception),
            (_, TodoTask) when ViolatesOurForeignKey(exception) => new TaskListNotFoundException(exception),
            // Added only: deleting a list that still has tasks is a 547 too.
            (_, TaskList) when entry.State == EntityState.Added && ViolatesOurForeignKey(exception) =>
                new AccountNotFoundException(exception),
            // A new turn's only foreign key is its owner too (SPEC 11.12).
            (_, AssistantTurn) when entry.State == EntityState.Added && ViolatesOurForeignKey(exception) =>
                new AccountNotFoundException(exception),
            // The budget's first call of a month adds the user's usage row (SPEC 11.9). Qualified, because the DbSet
            // property of the same name hides the type here.
            (_, Domain.Assistant.AssistantUsage) when entry.State == EntityState.Added && ViolatesOurForeignKey(exception) =>
                new AccountNotFoundException(exception),
            _ => null,
        };
    }

    /// <summary>SQL error 547 on one of our foreign keys (those without cascade, ADR-029).</summary>
    private bool ViolatesOurForeignKey(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: ConstraintViolation } sqlException
        && Model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.NoAction)
            .Any(foreignKey => sqlException.Message.Contains(
                $"\"{foreignKey.GetConstraintName()}\"",
                StringComparison.Ordinal));

    private static bool IsUniqueIndexViolation(
        DbUpdateException exception,
        [NotNullWhen(true)] out SqlException? sqlException)
    {
        sqlException = exception.InnerException as SqlException;
        return sqlException is { Number: 2601 or 2627 };
    }

    // Handlers pre-check names; this only catches races. The message must not contain the duplicate value.
    private static ConflictException ToConflict(SqlException exception)
    {
        var message = exception.Message;
        if (message.Contains(TaskListConfiguration.UniqueNameIndex, StringComparison.Ordinal))
        {
            return new ConflictException(DuplicateListNameMessage);
        }

        if (message.Contains(TaskListConfiguration.UniqueInboxIndex, StringComparison.Ordinal))
        {
            return new ConflictException(DuplicateInboxMessage);
        }

        if (message.Contains(AssistantTurnConfiguration.UniqueClientMessageIndex, StringComparison.Ordinal))
        {
            return new ConflictException(AlreadySentMessage);
        }

        if (message.Contains(AssistantTurnConfiguration.UniqueRunningTurnIndex, StringComparison.Ordinal))
        {
            return new ConflictException(StillAnsweringMessage);
        }

        return new ConflictException(UniqueViolationMessage);
    }
}
