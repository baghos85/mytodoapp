using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HandleAsync_FiveSendsAtOnce_OneRunsAndTheOthersAreStillAnswering()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);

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

    // The app on the same database, with the scripted model, the user signed in, and optionally every log captured.
    private WebApplicationFactory<Program> CreateHost(Guid userId, CapturingLoggerProvider? logs = null)
    {
        factory.Time.UtcNow = new DateTimeOffset(2030, 6, 15, 10, 0, 0, TimeSpan.Zero);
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
}
