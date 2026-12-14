using System.Data.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.Tasks.Common;
using MyTodoApp.Application.Tasks.CreateTasks;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Tasks.CreateTasks;

/// <summary>
/// CreateTasks (no endpoint; the assistant's batch create) on real SQL Server through the real registrations: all
/// tasks or none are saved, also when the database rejects only the last row, and other users' lists are not visible.
/// </summary>
public sealed class CreateTasksSqlServerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HandleAsync_TwentyTitlesToInbox_SavesAllInOrder()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);
        var titles = Enumerable.Range(1, CreateTasksCommand.MaxTitles).Select(i => $"Task {i}").ToList();

        var created = await HandleAsync(host, new CreateTasksCommand(titles));

        Assert.Equal(titles, created.Select(t => t.Title));
        Assert.All(created, t => Assert.Equal(TaskList.InboxName, t.ListName));
        var stored = await StoredTitlesAsync(userId);
        Assert.Equal(titles.Order(StringComparer.Ordinal), stored.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task HandleAsync_DatabaseRejectsTheLastRow_SavesNothing()
    {
        var userId = await AddUserAsync();
        var listId = await InboxIdAsync(userId);
        // The domain accepts every title; the database then rejects only the last row (its list does not exist).
        var breakLastRow = new BreakLastListId(listId);
        await using var host = CreateHost(userId, breakLastRow);

        await Assert.ThrowsAsync<ConflictException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", "Bread", "Apples"])));

        Assert.Equal(1, breakLastRow.Fired);
        Assert.Empty(await StoredTitlesAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_OneInvalidTitle_SavesNothing()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);

        var exception = await Assert.ThrowsAsync<DomainValidationException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", " ", "Apples"])));

        Assert.Equal("titles", exception.Field);
        Assert.Empty(await StoredTitlesAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_AnotherUsersList_ThrowsTaskListNotFoundAndSavesNothing()
    {
        var userId = await AddUserAsync();
        var otherId = await AddUserAsync();
        var otherInboxId = await InboxIdAsync(otherId);
        await using var host = CreateHost(userId);

        await Assert.ThrowsAsync<TaskListNotFoundException>(
            () => HandleAsync(host, new CreateTasksCommand(["Milk", "Bread"], otherInboxId)));

        Assert.Empty(await StoredTitlesAsync(userId));
        Assert.Empty(await StoredTitlesAsync(otherId));
    }

    private static async Task<IReadOnlyList<TaskDto>> HandleAsync(
        WebApplicationFactory<Program> host, CreateTasksCommand command)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<ICommandHandler<CreateTasksCommand, IReadOnlyList<TaskDto>>>();
        return await handler.HandleAsync(command, Ct);
    }

    // The app on the same database, with the user signed in and optionally an interceptor on its database commands.
    private WebApplicationFactory<Program> CreateHost(Guid userId, IInterceptor? interceptor = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICurrentUser>();
            services.AddScoped<ICurrentUser>(_ => new SignedIn(userId));
            if (interceptor is not null)
            {
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor));
            }
        }));

    private async Task<Guid> AddUserAsync()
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
        return user.Id;
    }

    private async Task<Guid> InboxIdAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.TaskLists.Where(l => l.UserId == userId && l.IsDefault).Select(l => l.Id).SingleAsync(Ct);
    }

    private async Task<List<string>> StoredTitlesAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Tasks.Where(t => t.UserId == userId).Select(t => t.Title).ToListAsync(Ct);
    }

    private sealed record SignedIn(Guid UserId) : ICurrentUser;

    /// <summary>
    /// In the first <c>INSERT INTO [Tasks]</c> command, points the last parameter that holds <paramref name="listId"/>
    /// (the last row's list) to a list that does not exist, so the database rejects that row only.
    /// </summary>
    private sealed class BreakLastListId(Guid listId) : DbCommandInterceptor
    {
        private int _fired;

        public int Fired => Volatile.Read(ref _fired);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Break(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Break(command);
            return ValueTask.FromResult(result);
        }

        private void Break(DbCommand command)
        {
            if (Fired > 0 || !command.CommandText.Contains("INSERT INTO [Tasks]", StringComparison.Ordinal))
            {
                return;
            }

            var listParameters = command.Parameters.Cast<DbParameter>().Where(p => listId.Equals(p.Value)).ToList();
            Assert.True(listParameters.Count > 1, "Expected one batched insert with every row.");
            listParameters[^1].Value = Guid.CreateVersion7();
            Interlocked.Increment(ref _fired);
        }
    }
}
