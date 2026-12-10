using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Assistant.SendMessage;

/// <summary>
/// SendMessage on real SQL Server through the real registrations, with the scripted model (SPEC 11.16): one turn at a
/// time under parallel sends, a resend never runs twice, a whole turn is stored, and no message content is logged.
/// </summary>
public sealed class SendMessageSqlServerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int Parallel = 5;

    private static readonly string[] NotRunAgain = ["This message was already sent.", "The assistant is still answering."];

    private static readonly DateTimeOffset Now = new(2030, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HandleAsync_FiveSendsAtOnce_OneRunsAndTheOthersAreStillAnswering()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);
        _ = host.Services; // Start the host once, before the parallel calls.

        var results = await Task.WhenAll(Enumerable.Range(0, Parallel).Select(_ => Task.Run(
            () => TryHandleAsync(host, new SendMessageCommand(Guid.CreateVersion7(), "Hi", "UTC")))));

        Assert.Equal(1, results.Count(r => r is null));
        Assert.All(results.Where(r => r is not null), r => Assert.Equal("The assistant is still answering.", r));
        Assert.Equal(1, await CountTurnsAsync(userId));
    }

    [Fact]
    public async Task HandleAsync_SameMessageSentFiveTimesAtOnce_IsStoredOnce()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);
        _ = host.Services; // Start the host once, before the parallel calls.
        var command = new SendMessageCommand(Guid.CreateVersion7(), "Add milk", "UTC");

        var results = await Task.WhenAll(
            Enumerable.Range(0, Parallel).Select(_ => Task.Run(() => TryHandleAsync(host, command))));

        // Which 409 a loser gets depends on which unique index SQL Server checks first; both mean "not run again".
        Assert.Equal(1, results.Count(r => r is null));
        Assert.All(
            results.Where(r => r is not null),
            r => Assert.Contains(r, NotRunAgain));
        Assert.Equal(1, await CountTurnsAsync(userId));
    }

    [Fact]
    public async Task Stream_WholeTurn_IsStoredAsCompletedWithItsActionsAndNothingSecretIsLogged()
    {
        var userId = await AddUserAsync();
        var logs = new CapturingLoggerProvider();
        await using var host = CreateHost(userId, logs);

        var events = await RunAsync(host, new SendMessageCommand(Guid.CreateVersion7(), "add Secret 7f3c today", "UTC"));

        var turn = await SingleTurnAsync(userId);
        Assert.Equal(new DoneEvent(turn.Id), events[^1]);
        Assert.Equal(AssistantTurnStatus.Completed, turn.Status);
        Assert.Equal("Done.", turn.AssistantText);
        Assert.Equal("create_task", turn.ActionsDone);

        // SPEC 11.12: at every level, no log contains the message, the task title or the answer.
        Assert.NotEmpty(logs.Entries);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains("7f3c", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandleAsync_CancelledAfterTheTurnWasStored_EndsItSoTheNextSendIsNotBlocked()
    {
        var userId = await AddUserAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        // The user leaves right when the conversation is trimmed: after the turn was stored, before the stream.
        var hook = new CommandHook(sql => sql.Contains("OFFSET", StringComparison.Ordinal), () => stop.Cancel());
        await using var host = CreateHost(userId, interceptor: hook);

        await Assert.ThrowsAnyAsync<Exception>(() => HandleAsync(host, Command("Hi"), stop.Token));

        Assert.Equal(1, hook.Fired);
        Assert.Equal(AssistantTurnStatus.Interrupted, (await SingleTurnAsync(userId)).Status);
        Assert.Null(await TryHandleAsync(host, Command("Hello again")));
    }

    [Fact]
    public async Task HandleAsync_HistoryFailsAfterTheTurnWasStored_EndsItAndRethrows()
    {
        var userId = await AddUserAsync();
        var hook = new CommandHook(
            sql => sql.Contains("[AssistantTurns]", StringComparison.Ordinal)
                && sql.Contains("<> @newTurnId", StringComparison.Ordinal),
            () => throw new InvalidOperationException("The database is down."));
        await using var host = CreateHost(userId, interceptor: hook);

        await Assert.ThrowsAsync<InvalidOperationException>(() => HandleAsync(host, Command("Hi"), Ct));

        Assert.Equal(1, hook.Fired);
        Assert.Equal(AssistantTurnStatus.Interrupted, (await SingleTurnAsync(userId)).Status);
        Assert.Null(await TryHandleAsync(host, Command("Hello again")));
    }

    [Fact]
    public async Task Stream_FinalSaveFails_SendsNoDoneAndLogsIt()
    {
        var userId = await AddUserAsync();
        var logs = new CapturingLoggerProvider();
        var hook = new CommandHook(
            sql => sql.Contains("UPDATE [AssistantTurns]", StringComparison.Ordinal),
            () => throw new InvalidOperationException("The database is down."));
        await using var host = CreateHost(userId, logs, hook);

        var events = await RunAsync(host, Command("Hi"));

        Assert.NotEmpty(events);
        Assert.DoesNotContain(events, e => e is DoneEvent or ErrorEvent);
        Assert.Equal(AssistantTurnStatus.Running, (await SingleTurnAsync(userId)).Status);
        Assert.Contains(logs.Entries, e => e.OriginalFormat == "Saving assistant turn {TurnId} failed");
    }

    [Fact]
    public async Task HandleAsync_StuckTurnClearedWhileBeingReleased_StoresTheNewTurn()
    {
        var userId = await AddUserAsync();
        factory.Time.UtcNow = Now;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.AssistantTurns.Add(AssistantTurn.Start(userId, Guid.CreateVersion7(), "Stuck", Now.AddMinutes(-3)));
            await context.SaveChangesAsync(Ct);
        }

        // Right before the stuck turn is set to Interrupted (however that UPDATE is written), Clear on another device
        // deletes it.
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            sql => sql.StartsWith("UPDATE", StringComparison.Ordinal)
                && sql.Contains("[AssistantTurns]", StringComparison.Ordinal))
        {
            Sql = $"DELETE FROM AssistantTurns WHERE UserId = '{userId}'",
        };
        await using var host = CreateHost(userId, interceptor: race);

        Assert.Null(await TryHandleAsync(host, Command("Hi")));

        Assert.Equal(1, race.Fired);
        var turn = await SingleTurnAsync(userId);
        Assert.Equal("Hi", turn.UserText);
        Assert.Equal(AssistantTurnStatus.Running, turn.Status);
    }

    private static SendMessageCommand Command(string message) => new(Guid.CreateVersion7(), message, "UTC");

    private static async Task HandleAsync(WebApplicationFactory<Program> host, SendMessageCommand command, CancellationToken ct)
    {
        await using var request = host.Services.CreateAsyncScope();
        var handler = request.ServiceProvider
            .GetRequiredService<ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>>();
        await handler.HandleAsync(command, ct);
    }

    // The app on the same database, with the scripted model, the user signed in, and optionally every log captured
    // and an interceptor on its database commands.
    private WebApplicationFactory<Program> CreateHost(
        Guid userId, CapturingLoggerProvider? logs = null, IInterceptor? interceptor = null)
    {
        factory.Time.UtcNow = Now;
        return factory.WithWebHostBuilder(builder => builder
            .UseSetting("Assistant:UseFakeModel", "true")
            .ConfigureLogging(logging =>
            {
                if (logs is not null)
                {
                    // A rule for this provider wins over the app's own level settings: really every level.
                    logging.AddProvider(logs).AddFilter<CapturingLoggerProvider>(_ => true);
                }
            })
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser>(_ => new SignedIn(userId));
                if (interceptor is not null)
                {
                    services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor));
                }
            }));
    }

    // Null when the handler stored the turn, otherwise the 409 text.
    private static async Task<string?> TryHandleAsync(WebApplicationFactory<Program> host, SendMessageCommand command)
    {
        await using var request = host.Services.CreateAsyncScope();
        var handler = request.ServiceProvider
            .GetRequiredService<ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>>();
        try
        {
            await handler.HandleAsync(command, Ct);
            return null;
        }
        catch (ConflictException exception)
        {
            return exception.Message;
        }
    }

    private static async Task<List<AssistantEvent>> RunAsync(WebApplicationFactory<Program> host, SendMessageCommand command)
    {
        await using var request = host.Services.CreateAsyncScope();
        var handler = request.ServiceProvider
            .GetRequiredService<ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>>();

        var events = new List<AssistantEvent>();
        await foreach (var assistantEvent in (await handler.HandleAsync(command, Ct)).WithCancellation(Ct))
        {
            events.Add(assistantEvent);
        }

        return events;
    }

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

    private async Task<int> CountTurnsAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantTurns.CountAsync(t => t.UserId == userId, Ct);
    }

    private async Task<AssistantTurn> SingleTurnAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantTurns.SingleAsync(t => t.UserId == userId, Ct);
    }

    private sealed record SignedIn(Guid UserId) : ICurrentUser;

    /// <summary>Runs <paramref name="onMatch"/> once, right before the first command that matches.</summary>
    private sealed class CommandHook(Func<string, bool> matches, Action onMatch) : DbCommandInterceptor
    {
        private int _fired;

        public int Fired => Volatile.Read(ref _fired);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Before(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Before(command);
            return ValueTask.FromResult(result);
        }

        private void Before(DbCommand command)
        {
            if (matches(command.CommandText) && Interlocked.Exchange(ref _fired, 1) == 0)
            {
                onMatch();
            }
        }
    }
}
