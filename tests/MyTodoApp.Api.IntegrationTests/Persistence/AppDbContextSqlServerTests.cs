using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Persistence;

/// <summary>
/// SQL Server-specific schema behaviour (ADR-022): migrations, case-insensitive unique names, the filtered Inbox
/// index, foreign keys without cascades and the Data Protection key table. Runs against this class's migrated database.
/// </summary>
public sealed class AppDbContextSqlServerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int ForeignKeyViolation = 547;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_EmptyDatabase_AppliesAllMigrationsAndMatchesModel()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var applied = await context.Database.GetAppliedMigrationsAsync(Ct);
        var pending = await context.Database.GetPendingMigrationsAsync(Ct);

        Assert.Contains(applied, m => m.EndsWith("_InitialCreate", StringComparison.Ordinal));
        Assert.Empty(pending);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task SaveChangesAsync_NewUser_InsertsUserAndInbox()
    {
        var user = await AddUserAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var inbox = await context.TaskLists.AsNoTracking().SingleAsync(l => l.UserId == user.Id, Ct);
        Assert.True(inbox.IsDefault);
        Assert.Equal(TaskList.InboxName, inbox.Name);
        Assert.Equal(DateTimeKind.Utc, inbox.CreatedAt.Kind);
    }

    [Fact]
    public async Task SaveChangesAsync_ListNameDiffersOnlyInCaseForSameUser_ThrowsConflictException()
    {
        var user = await AddUserAsync();
        await AddListAsync(user.Id, "Groceries");

        var exception = await Assert.ThrowsAsync<ConflictException>(() => AddListAsync(user.Id, "GROCERIES"));

        Assert.Equal("A list with this name already exists.", exception.Message);
    }

    [Fact]
    public async Task SaveChangesAsync_SameListNameForAnotherUser_IsAllowed()
    {
        var first = await AddUserAsync();
        var second = await AddUserAsync();
        await AddListAsync(first.Id, "Groceries");

        await AddListAsync(second.Id, "Groceries");

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await context.TaskLists.AnyAsync(l => l.UserId == second.Id && l.Name == "Groceries", Ct));
    }

    [Fact]
    public async Task SaveChangesAsync_SecondDefaultListForUser_ThrowsConflictException()
    {
        var user = await AddUserAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Rename the existing Inbox around the domain guard, so only the filtered IsDefault index can fail.
        var inbox = await context.TaskLists.SingleAsync(l => l.UserId == user.Id, Ct);
        context.Entry(inbox).Property(l => l.Name).CurrentValue = "Old Inbox";
        await context.SaveChangesAsync(Ct);

        context.TaskLists.Add(TaskList.CreateInbox(user.Id, factory.Time.GetUtcNow()));
        var exception = await Assert.ThrowsAsync<ConflictException>(() => context.SaveChangesAsync(Ct));

        Assert.Equal(AppDbContext.DuplicateInboxMessage, exception.Message);
    }

    // No database cascades (ADR-029): the handlers delete children first, so a forgotten child fails loudly.
    [Fact]
    public async Task DeleteList_WithTasks_IsRejectedByForeignKeyAndDeletesNothing()
    {
        var user = await AddUserAsync();
        var list = await AddListAsync(user.Id, "Groceries");
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Tasks.Add(TodoTask.Create(user.Id, list.Id, "Milk", null, null, TaskPriority.Medium, factory.Time.GetUtcNow()));
        await context.SaveChangesAsync(Ct);

        var exception = await Assert.ThrowsAsync<SqlException>(
            () => context.TaskLists.Where(l => l.Id == list.Id).ExecuteDeleteAsync(Ct));

        Assert.Equal(ForeignKeyViolation, exception.Number);
        Assert.True(await context.TaskLists.AnyAsync(l => l.Id == list.Id, Ct));
        Assert.Equal(1, await context.Tasks.CountAsync(t => t.ListId == list.Id, Ct));
    }

    // A list row and 547 on one of our foreign keys too, but the account exists: not an AccountNotFoundException (#83).
    [Fact]
    public async Task SaveChangesAsync_DeletedListStillHasTasks_IsNotTranslated()
    {
        var user = await AddUserAsync();
        var list = await AddListAsync(user.Id, "Groceries");
        await TaskListsApi.AddTasksAsync(factory, user.Id, list.Id, open: 1, completed: 0);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.TaskLists.Remove(await context.TaskLists.SingleAsync(l => l.Id == list.Id, Ct));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));

        Assert.Equal(ForeignKeyViolation, Assert.IsType<SqlException>(exception.InnerException).Number);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_OtherForeignKeyViolation_IsNotAConflict()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.ExecuteInTransactionAsync(
            async token =>
            {
                context.UserClaims.Add(new() { UserId = Guid.CreateVersion7(), ClaimType = "x", ClaimValue = "x" });
                await context.SaveChangesAsync(token);
            },
            Ct));

        Assert.Equal(ForeignKeyViolation, Assert.IsType<SqlException>(exception.InnerException).Number);
    }

    [Fact]
    public async Task DeleteUser_WithLists_IsRejectedByForeignKeyAndDeletesNothing()
    {
        var user = await AddUserAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var exception = await Assert.ThrowsAsync<SqlException>(
            () => context.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync(Ct));

        Assert.Equal(ForeignKeyViolation, exception.Number);
        Assert.True(await context.Users.AnyAsync(u => u.Id == user.Id, Ct));
        Assert.True(await context.TaskLists.AnyAsync(l => l.UserId == user.Id && l.IsDefault, Ct));
    }

    [Fact]
    public async Task ReadBack_CompletedTask_KeepsUtcKindDateAndPriority()
    {
        var user = await AddUserAsync();
        Guid taskId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var inbox = await context.TaskLists.SingleAsync(l => l.UserId == user.Id, Ct);
            var task = TodoTask.Create(
                user.Id, inbox.Id, "Pay rent", null, new DateOnly(2099, 12, 31), TaskPriority.High, factory.Time.GetUtcNow());
            task.Complete(factory.Time.GetUtcNow());
            context.Tasks.Add(task);
            await context.SaveChangesAsync(Ct);
            taskId = task.Id;
        }

        await using var freshScope = factory.Services.CreateAsyncScope();
        var fresh = freshScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await fresh.Tasks.AsNoTracking().SingleAsync(t => t.Id == taskId, Ct);
        Assert.Equal(DateTimeKind.Utc, stored.CompletedAt!.Value.Kind);
        Assert.Equal(factory.Time.GetUtcNow().UtcDateTime, stored.CompletedAt.Value);
        Assert.Equal(new DateOnly(2099, 12, 31), stored.DueDate);
        Assert.Equal(TaskPriority.High, stored.Priority);
    }

    [Fact]
    public async Task DataProtection_ProtectValue_PersistsKeyInDataProtectionKeysTable()
    {
        var protector = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("tests");

        var protectedValue = protector.Protect("hello");

        Assert.Equal("hello", protector.Unprotect(protectedValue));
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await context.DataProtectionKeys.AnyAsync(Ct));
    }

    [Fact]
    public async Task SaveChangesAsync_SecondRunningTurnOfAUser_ThrowsStillAnswering()
    {
        var user = await AddUserAsync();
        await AddTurnAsync(StartTurn(user.Id));

        var exception = await Assert.ThrowsAsync<ConflictException>(() => AddTurnAsync(StartTurn(user.Id)));

        Assert.Equal("The assistant is still answering.", exception.Message);
    }

    [Fact]
    public async Task SaveChangesAsync_SameClientMessageIdTwice_ThrowsAlreadySent()
    {
        var user = await AddUserAsync();
        var first = StartTurn(user.Id);
        first.Finish(AssistantTurnStatus.Completed);
        await AddTurnAsync(first);

        var resend = AssistantTurn.Start(user.Id, first.ClientMessageId, "Hi", factory.Time.GetUtcNow());
        var exception = await Assert.ThrowsAsync<ConflictException>(() => AddTurnAsync(resend));

        Assert.Equal("This message was already sent.", exception.Message);
    }

    [Fact]
    public async Task SaveChangesAsync_NewTurnAfterAFinishedOne_IsAllowed()
    {
        var user = await AddUserAsync();
        var finished = StartTurn(user.Id);
        finished.Finish(AssistantTurnStatus.Failed);
        await AddTurnAsync(finished);

        await AddTurnAsync(StartTurn(user.Id));

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await context.AssistantTurns.CountAsync(t => t.UserId == user.Id, Ct));
    }

    [Fact]
    public async Task SaveChangesAsync_TurnOfADeletedAccount_ThrowsAccountNotFound()
    {
        var turnOfNobody = StartTurn(Guid.CreateVersion7());

        await Assert.ThrowsAsync<AccountNotFoundException>(() => AddTurnAsync(turnOfNobody));
    }

    [Fact]
    public async Task TrimAsync_27Turns_KeepsTheNewest25()
    {
        var user = await AddUserAsync();
        var turnIds = await AddFinishedTurnsAsync(user.Id, 27);

        await TrimAsync(user.Id);

        Assert.Equal(turnIds.Skip(2), await TurnIdsOfAsync(user.Id));
    }

    [Fact]
    public async Task TrimAsync_WhileAnotherUserHoldsWriteLocksOnTheirTurns_CompletesWithoutWaiting()
    {
        var user = await AddUserAsync();
        var other = await AddUserAsync();
        await AddFinishedTurnsAsync(user.Id, 27);
        var otherTurnIds = await AddFinishedTurnsAsync(other.Id, 27);

        await using (var otherWrites = await LockTurnsOfAsync(other.Id))
        {
            var trim = TrimAsync(user.Id);
            var finished = await Task.WhenAny(trim, Task.Delay(TimeSpan.FromSeconds(10), Ct)) == trim;

            Assert.True(finished, "Trimming waited for another user's locked turns.");
            await trim;
        }

        Assert.Equal(25, (await TurnIdsOfAsync(user.Id)).Count);
        Assert.Equal(otherTurnIds, await TurnIdsOfAsync(other.Id));
    }

    // Finished turns, one minute apart; returns their ids, oldest first.
    private async Task<List<Guid>> AddFinishedTurnsAsync(Guid userId, int count)
    {
        var start = factory.Time.GetUtcNow();
        var turns = new List<AssistantTurn>();
        for (var i = 0; i < count; i++)
        {
            var turn = AssistantTurn.Start(userId, Guid.CreateVersion7(), $"Message {i}", start.AddMinutes(i));
            turn.Finish(AssistantTurnStatus.Completed);
            turns.Add(turn);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.AssistantTurns.AddRange(turns);
        await context.SaveChangesAsync(Ct);
        return turns.Select(t => t.Id).ToList();
    }

    private async Task<List<Guid>> TurnIdsOfAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantTurns
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.CreatedAt)
            .Select(t => t.Id)
            .ToListAsync(Ct);
    }

    private async Task TrimAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await AssistantConversation.TrimAsync(context, userId, Ct);
    }

    /// <summary>
    /// An open transaction that has updated all of <paramref name="userId"/>'s turns, so it holds exclusive locks
    /// on them until disposed (rolled back), like another user's message being saved.
    /// </summary>
    private async Task<SqlConnection> LockTurnsOfAsync(Guid userId)
    {
        var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Ct);
        var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE AssistantTurns SET AssistantText = N'Busy' WHERE UserId = @userId;";
        command.Parameters.AddWithValue("@userId", userId);
        await command.ExecuteNonQueryAsync(Ct);
        return connection;
    }

    private AssistantTurn StartTurn(Guid userId) =>
        AssistantTurn.Start(userId, Guid.CreateVersion7(), "Hi", factory.Time.GetUtcNow());

    private async Task AddTurnAsync(AssistantTurn turn)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.AssistantTurns.Add(turn);
        await context.SaveChangesAsync(Ct);
    }

    private async Task<User> AddUserAsync()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var user = new User
        {
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        };
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user;
    }

    private async Task<TaskList> AddListAsync(Guid userId, string name)
    {
        var list = TaskList.Create(userId, name, factory.Time.GetUtcNow());
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.TaskLists.Add(list);
        await context.SaveChangesAsync(Ct);
        return list;
    }
}
