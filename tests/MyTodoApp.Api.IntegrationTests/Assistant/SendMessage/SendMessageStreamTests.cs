using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Assistant.Common;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Assistant.SendMessage;

/// <summary>
/// Endpoint 22 when requests overlap or the client leaves (SPEC 11.7, 11.13): one turn at a time, a disconnect stops
/// the model call, and a turn always ends, also when its stream was never read. No fixed waits: the test host signals
/// when the model was called and when a request has finished on the server.
/// </summary>
public sealed class SendMessageStreamTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateTimeOffset Now = new(2030, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SendMessage_TwoAtOnce_OneStreamsAndTheOtherIs409StillAnswering()
    {
        factory.Time.UtcNow = Now;
        // Model calls wait at the gate, so the first turn is still running when the second send is checked.
        await using var host = AssistantTestHost.Create(factory, holdModelCalls: true);
        var (client, user) = await host.SignInAsync();
        using var _ = client;

        var sends = new[]
        {
            Task.Run(() => client.Http.SendMessageAsync("Hi"), Ct),
            Task.Run(() => client.Http.SendMessageAsync("Hello"), Ct),
        };
        var firstDone = await Task.WhenAny(sends);
        await host.WaitForModelCallAsync();
        host.ReleaseModelCalls();
        var responses = await Task.WhenAll(sends);

        try
        {
            // The loser can only finish before the gate opens, so it answers first.
            var conflict = await firstDone;
            var problem = await AuthApi.ReadProblemAsync(conflict, HttpStatusCode.Conflict);
            Assert.Equal("The assistant is still answering.", problem.GetProperty("detail").GetString());
            var stream = Assert.Single(responses, r => r != conflict);
            Assert.Equal("done", AssistantApi.Types(await AssistantApi.ReadEventsAsync(stream))[^1]);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        Assert.Equal(1, host.ModelCalls);
        Assert.Equal(AssistantTurnStatus.Completed, (await SingleTurnAsync(user.Id)).Status);
    }

    [Fact]
    public async Task SendMessage_ClientLeavesWhileTheModelIsAnswering_StopsTheCallAndEndsTheTurnInterrupted()
    {
        factory.Time.UtcNow = Now;
        await using var host = AssistantTestHost.Create(factory);
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        using var leave = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        // "[slow]" makes the scripted model wait until its call is cancelled.
        var send = client.Http.SendMessageAsync("[slow]", ct: leave.Token);
        await host.WaitForModelCallAsync();
        await leave.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
        // The request finishes on the server only if the disconnect stopped the waiting model call.
        await host.WaitForSendFinishedAsync();
        var turn = await SingleTurnAsync(user.Id);
        Assert.Equal(AssistantTurnStatus.Interrupted, turn.Status);
        Assert.Equal(1, host.ModelCalls);

        // Nothing is left running: the next message is answered at once.
        using var next = await client.Http.SendMessageAsync("Hi");
        Assert.Equal("done", AssistantApi.Types(await AssistantApi.ReadEventsAsync(next))[^1]);
    }

    [Theory]
    [InlineData(AfterHandler.AbortRequest)]
    [InlineData(AfterHandler.StartResponse)]
    public async Task SendMessage_StreamNeverRead_EndsTheTurnInterruptedWithoutCallingTheModel(AfterHandler afterHandler)
    {
        factory.Time.UtcNow = Now;
        Guid userId;
        await using (var disturbed = AssistantTestHost.Create(factory, afterHandler: afterHandler))
        {
            var (client, user) = await disturbed.SignInAsync();
            using var _ = client;
            userId = user.Id;

            // The handler stored the turn as Running and returned its stream; then the client was gone, or the result
            // failed before reading it. What the client gets is broken either way; the server is what is tested.
            await SendIgnoringTheAnswerAsync(client.Http);
            await disturbed.WaitForSendFinishedAsync();

            Assert.Equal(AssistantTurnStatus.Interrupted, (await SingleTurnAsync(userId)).Status);
            Assert.Equal(0, disturbed.ModelCalls);
            Assert.Equal(0, await UserUsageAsync(userId));
        }

        // Not stuck for two minutes: the next message, on a normal host, runs.
        await using var host = AssistantTestHost.Create(factory);
        using var again = host.App.CreateCookieClient(factory.Time);
        using (var login = await again.Http.LoginAsync(await EmailOfAsync(userId)))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var next = await again.Http.SendMessageAsync("Hi");
        Assert.Equal("done", AssistantApi.Types(await AssistantApi.ReadEventsAsync(next))[^1]);
    }

    private static async Task SendIgnoringTheAnswerAsync(HttpClient client)
    {
        try
        {
            using var response = await client.SendMessageAsync("Hi");
            await response.Content.ReadAsStringAsync(Ct);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            // Aborted, or (the test server passes server errors on) the result failed after the response had started.
        }
    }

    private async Task<AssistantTurn> SingleTurnAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantTurns.AsNoTracking().SingleAsync(t => t.UserId == userId, Ct);
    }

    private async Task<long> UserUsageAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantUsage
            .Where(u => u.UserId == userId)
            .Select(u => u.CostNanoUsd)
            .SingleOrDefaultAsync(Ct);
    }

    private async Task<string> EmailOfAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Users.Where(u => u.Id == userId).Select(u => u.Email!).SingleAsync(Ct);
    }
}
