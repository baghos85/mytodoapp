using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Assistant.Common;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Assistant.SendMessage;

/// <summary>
/// Endpoint 22, <c>POST /api/v1/assistant/messages</c> (SPEC 11.4, 11.5, 11.13): the event stream and the answers
/// before it. The scripted model (<see cref="AssistantTestHost"/>) allows every user; the base factory allows nobody.
/// </summary>
public sealed class SendMessageTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateTimeOffset Now = new(2030, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private static readonly string LongMessage = new('x', AssistantTurn.UserTextMaxLength + 1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string> InvalidFields => new()
    {
        { """{"message":"Hi","timeZone":"UTC"}""", "clientMessageId", "The client message id is required." },
        { Body(message: null), "message", "The message must be between 1 and 2000 characters." },
        { Body(message: " \n\t "), "message", "The message must be between 1 and 2000 characters." },
        { Body(message: LongMessage), "message", "The message must be between 1 and 2000 characters." },
        { Body(timeZone: null), "timeZone", "The time zone is missing or unknown." },
        { Body(timeZone: ""), "timeZone", "The time zone is missing or unknown." },
        { Body(timeZone: "Mars/Olympus"), "timeZone", "The time zone is missing or unknown." },
    };

    [Fact]
    public async Task SendMessage_AddATaskForToday_StreamsTheToolTheChangeTheTextAndDone()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;

        using var response = await client.Http.SendMessageAsync("add Buy milk today");

        // SPEC 11.13: no buffering in nginx, nothing cached.
        Assert.Equal(["no"], response.Headers.GetValues("X-Accel-Buffering"));
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var events = await AssistantApi.ReadEventsAsync(response);
        var turnId = Assert.Single(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(
            [
                """{"type":"toolCalled","tool":"create_task","status":"succeeded"}""",
                """{"type":"dataChanged","resources":["tasks","lists"]}""",
                """{"type":"textDelta","text":"Do"}""",
                """{"type":"textDelta","text":"ne."}""",
                $$"""{"type":"done","turnId":"{{turnId}}"}""",
            ],
            events);

        var task = Assert.Single((await client.Http.GetTodayTasksOkAsync("UTC")).Items);
        Assert.Equal("Buy milk", task.Title);
        Assert.Equal("2030-06-15", task.DueDate);
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.Equal("completed", turn.GetProperty("status").GetString());
        Assert.Equal("Done.", turn.GetProperty("assistantText").GetString());
        Assert.Equal(["create_task"], turn.GetProperty("actionsDone").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task SendMessage_AddSeveralTasks_StreamsTheCountAndStoresItInActionsDone()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.SendMessageAsync("add tasks Bread, Milk, Eggs");

        var events = await AssistantApi.ReadEventsAsync(response);
        var turnId = Assert.Single(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(
            [
                """{"type":"toolCalled","tool":"create_tasks","status":"succeeded","count":3}""",
                """{"type":"dataChanged","resources":["tasks","lists"]}""",
                """{"type":"textDelta","text":"Do"}""",
                """{"type":"textDelta","text":"ne."}""",
                $$"""{"type":"done","turnId":"{{turnId}}"}""",
            ],
            events);

        var tasks = (await client.Http.GetListTasksOkAsync(inbox.Id)).Items;
        Assert.Equal(["Bread", "Eggs", "Milk"], tasks.Select(t => t.Title).Order());
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.Equal(["create_tasks:3"], turn.GetProperty("actionsDone").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task SendMessage_MakeAListWithTasks_CreatesBothWithTwoTools()
    {
        await using var host = CreateHost();
        var (client, _) = await host.SignInAsync();
        using var __ = client;

        using var response = await client.Http.SendMessageAsync("make list Trip with Passport, Tickets");

        var events = await AssistantApi.ReadEventsAsync(response);
        Assert.Equal(
            """{"type":"toolCalled","tool":"create_list","status":"succeeded"}""",
            Assert.Single(events, e => e.Contains("\"create_list\"", StringComparison.Ordinal)));
        Assert.Contains("""{"type":"toolCalled","tool":"create_tasks","status":"succeeded","count":2}""", events);
        var trip = Assert.Single(await client.Http.GetListsOkAsync(), l => l.Name == "Trip");
        Assert.Equal(
            ["Passport", "Tickets"],
            (await client.Http.GetListTasksOkAsync(trip.Id)).Items.Select(t => t.Title).Order());
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.Equal(
            ["create_list", "create_tasks:2"],
            turn.GetProperty("actionsDone").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task SendMessage_MakeAListThatExists_ReportsFailedAndCreatesNothing()
    {
        await using var host = CreateHost();
        var (client, _) = await host.SignInAsync();
        using var __ = client;
        await client.Http.CreateListOkAsync("Trip");

        using var response = await client.Http.SendMessageAsync("make list trip");

        var events = await AssistantApi.ReadEventsAsync(response);
        Assert.Equal("""{"type":"toolCalled","tool":"create_list","status":"failed"}""", events[0]);
        Assert.DoesNotContain(events, e => e.Contains("dataChanged", StringComparison.Ordinal));
        Assert.Single(await client.Http.GetListsOkAsync(), l => !l.IsDefault);
        Assert.Empty(Assert.Single(await client.Http.GetTurnsOkAsync()).GetProperty("actionsDone").EnumerateArray());
    }

    [Fact]
    public async Task SendMessage_DeleteMyTask_StreamsTheConfirmationAndDeletesNothing()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id, "Buy milk");

        using var response = await client.Http.SendMessageAsync($"delete {task.Id}");

        var events = await AssistantApi.ReadEventsAsync(response);
        var turnId = Assert.Single(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(["confirmationRequired", "toolCalled", "textDelta", "textDelta", "done"], AssistantApi.Types(events));
        using (var confirmation = JsonDocument.Parse(events[0]))
        {
            var root = confirmation.RootElement;
            Assert.Equal("deleteTask", root.GetProperty("action").GetString());
            Assert.Equal(task.Id, root.GetProperty("taskId").GetGuid());
            Assert.Equal($"Delete \"Buy milk\" ({inbox.Name})?", root.GetProperty("summary").GetString());
        }

        Assert.Equal("""{"type":"toolCalled","tool":"delete_task","status":"succeeded"}""", events[1]);
        Assert.Equal($$"""{"type":"done","turnId":"{{turnId}}"}""", events[^1]);

        // Only the card: the task is still there, and the stored turn shows the card again.
        Assert.Equal("Buy milk", (await client.Http.GetTaskOkAsync(task.Id)).Title);
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.Equal("Done.", turn.GetProperty("assistantText").GetString());
        Assert.Empty(turn.GetProperty("actionsDone").EnumerateArray());
        Assert.Equal(task.Id, turn.GetProperty("confirmation").GetProperty("taskId").GetGuid());
    }

    [Fact]
    public async Task SendMessage_DeleteAnotherUsersTask_ShowsNoConfirmationAndKeepsTheirTask()
    {
        await using var host = CreateHost();
        var (other, _) = await host.SignInAsync();
        using var __ = other;
        var otherTask = await other.Http.CreateTaskOkAsync((await other.Http.GetInboxAsync()).Id, "Secret");
        var (client, _) = await host.SignInAsync();
        using var _ = client;

        using var response = await client.Http.SendMessageAsync($"delete {otherTask.Id}");

        var events = await AssistantApi.ReadEventsAsync(response);
        Assert.Equal(["toolCalled", "textDelta", "textDelta", "done"], AssistantApi.Types(events));
        Assert.Equal("""{"type":"toolCalled","tool":"delete_task","status":"failed"}""", events[0]);
        Assert.DoesNotContain(events, e => e.Contains(otherTask.Id.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(events, e => e.Contains("Secret", StringComparison.Ordinal));
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.DoesNotContain("Secret", turn.GetProperty("assistantText").GetString() ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, turn.GetProperty("confirmation").ValueKind);
        Assert.Equal("Secret", (await other.Http.GetTaskOkAsync(otherTask.Id)).Title);
    }

    [Fact]
    public async Task SendMessage_Question_StreamsTheAnswerAndDoneWithTheStoredTurn()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        var clientMessageId = Guid.CreateVersion7();

        using var response = await client.Http.SendMessageAsync("  What can you do?  ", clientMessageId, "Europe/Paris");

        var events = await AssistantApi.ReadEventsAsync(response);
        Assert.Equal(["textDelta", "textDelta", "done"], AssistantApi.Types(events));
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.Equal($$"""{"type":"done","turnId":"{{turn.GetProperty("id").GetGuid()}}"}""", events[^1]);
        Assert.Equal(clientMessageId, turn.GetProperty("clientMessageId").GetGuid());
        Assert.Equal("What can you do?", turn.GetProperty("userText").GetString());
        Assert.Equal("Hello from the scripted assistant.", turn.GetProperty("assistantText").GetString());
        Assert.Equal("completed", turn.GetProperty("status").GetString());
        Assert.Equal(1, host.ModelCalls);
        Assert.Single(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
    }

    [Fact]
    public async Task SendMessage_ProviderBusy_StreamsExactlyOneErrorAndNoDone()
    {
        await using var host = CreateHost();
        var (client, _) = await host.SignInAsync();
        using var __ = client;

        using var response = await client.Http.SendMessageAsync("[busy]");

        Assert.Equal(
            ["""{"type":"error","title":"The assistant is busy","detail":"Please try again in a minute."}"""],
            await AssistantApi.ReadEventsAsync(response));
        var turn = Assert.Single(await client.Http.GetTurnsOkAsync());
        Assert.Equal("failed", turn.GetProperty("status").GetString());
    }

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task SendMessage_InvalidField_Returns400WithThatFieldAndStoresNothing(
        string body, string field, string message)
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendMessageBodyAsync(body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal([message], AuthApi.Errors(problem, field));
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(factory, user.Id));
    }

    [Fact]
    public async Task SendMessage_EmptyBody_Returns400WithEveryField()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendMessageBodyAsync("{}");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(
            ["clientMessageId", "message", "timeZone"],
            problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order());
    }

    [Theory]
    [InlineData("""{"clientMessageId":"not-a-uuid","message":"Hi","timeZone":"UTC"}""")]
    [InlineData("""{"clientMessageId":42,"message":"Hi","timeZone":"UTC"}""")]
    [InlineData("""{"clientMessageId":""")]
    public async Task SendMessage_MalformedJsonOrNonUuidId_Returns400WithoutAFieldKey(string body)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendMessageBodyAsync(body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.False(problem.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task SendMessage_NotJson_Returns415()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendMessageBodyAsync(Body(), "text/plain");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task SendMessage_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.SendMessageAsync("Hi");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    // The other device's cookie outlives the account by up to 5 minutes (SPEC 7.2); the new turn's foreign key fails.
    [Fact]
    public async Task SendMessage_AccountDeletedWithCookieStillValid_Returns401AndStoresNothing()
    {
        await using var host = CreateHost();
        var (other, user) = await host.SignInAsync();
        using var otherDevice = other;
        using var client = host.App.CreateCookieClient(factory.Time);
        using (var login = await client.Http.LoginAsync(user.Email))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using (var deleted = await other.Http.DeleteMeWithPasswordAsync(user.Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var response = await client.Http.SendMessageAsync("Hi");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.False(problem.TryGetProperty("detail", out _));
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(0, host.ModelCalls);
    }

    [Fact]
    public async Task SendMessage_NotAllowed_Returns403AndStoresNothing()
    {
        // The base factory has no model and no allowed users.
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendMessageAsync("Hi");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Forbidden);
        Assert.Equal("The assistant is not available for your account.", problem.GetProperty("detail").GetString());
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(factory, user.Id));
    }

    [Fact]
    public async Task SendMessage_SameClientMessageIdAgain_Returns409AlreadySent()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        var clientMessageId = Guid.CreateVersion7();
        using (var first = await client.Http.SendMessageAsync("Hi", clientMessageId))
        {
            Assert.Equal("done", AssistantApi.Types(await AssistantApi.ReadEventsAsync(first))[^1]);
        }

        using var response = await client.Http.SendMessageAsync("Hi", clientMessageId);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("This message was already sent.", problem.GetProperty("detail").GetString());
        Assert.Single(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(1, host.ModelCalls);
    }

    [Fact]
    public async Task SendMessage_AnotherTurnIsRunning_Returns409StillAnswering()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        var running = await AssistantApi.AddTurnAsync(
            host.App, user.Id, Now, AssistantTurnStatus.Running, minutesAgo: 1);

        using var response = await client.Http.SendMessageAsync("Hi");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("The assistant is still answering.", problem.GetProperty("detail").GetString());
        Assert.Equal([running.Id], await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(0, host.ModelCalls);
    }

    [Fact]
    public async Task SendMessage_UserAllowanceUsedUp_Returns429UserLimitWithResetsAt()
    {
        await using var host = CreateHost();
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        // The default user limit is $2.
        await AssistantApi.SetUserUsageAsync(host.App, user.Id, Now, 2_000_000_000);

        using var response = await client.Http.SendMessageAsync("Hi");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.TooManyRequests);
        Assert.Equal("userLimit", problem.GetProperty("code").GetString());
        Assert.Equal("2030-07-01T00:00:00Z", problem.GetProperty("resetsAt").GetString());
        Assert.Equal(
            "You have used your assistant allowance for this month. It resets on 1 July 2030 (UTC).",
            problem.GetProperty("detail").GetString());
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal(0, host.ModelCalls);
    }

    [Fact]
    public async Task SendMessage_AppLimitUsedUp_Returns429AppLimitWithResetsAt()
    {
        // The app limit is shared by every user, so this test uses a month of its own.
        var month = new DateTimeOffset(2031, 2, 10, 8, 0, 0, TimeSpan.Zero);
        await using var host = CreateHost(month);
        var (client, user) = await host.SignInAsync();
        using var _ = client;
        await SetAppUsageAsync(month, 10_000_000_000);

        using var response = await client.Http.SendMessageAsync("Hi");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.TooManyRequests);
        Assert.Equal("appLimit", problem.GetProperty("code").GetString());
        Assert.Equal("2031-03-01T00:00:00Z", problem.GetProperty("resetsAt").GetString());
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
    }

    [Fact]
    public async Task SendMessage_AnotherUsersRunningTurnAndUsedUpAllowance_DoNotBlockMe()
    {
        await using var host = CreateHost();
        var (other, otherUser) = await host.SignInAsync();
        other.Dispose();
        var otherTurn = await AssistantApi.AddTurnAsync(host.App, otherUser.Id, Now, AssistantTurnStatus.Running);
        await AssistantApi.SetUserUsageAsync(host.App, otherUser.Id, Now, 2_000_000_000);
        var (client, user) = await host.SignInAsync();
        using var _ = client;

        using var response = await client.Http.SendMessageAsync("Hi");

        var events = await AssistantApi.ReadEventsAsync(response);
        var myTurn = Assert.Single(await AssistantApi.TurnIdsOfAsync(host.App, user.Id));
        Assert.Equal($$"""{"type":"done","turnId":"{{myTurn}}"}""", events[^1]);
        Assert.Equal([otherTurn.Id], await AssistantApi.TurnIdsOfAsync(host.App, otherUser.Id));
    }

    private static string Body(string? message = "Hi", string? timeZone = "UTC") =>
        JsonSerializer.Serialize(new { clientMessageId = Guid.CreateVersion7(), message, timeZone });

    private AssistantTestHost CreateHost(DateTimeOffset? now = null)
    {
        factory.Time.UtcNow = now ?? Now;
        return AssistantTestHost.Create(factory);
    }

    private async Task SetAppUsageAsync(DateTimeOffset now, long costNanoUsd)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var month = AssistantMonth.Of(now);
        context.AssistantAppUsage.Add(AssistantAppUsage.Start(now));
        await context.SaveChangesAsync(Ct);
        await context.AssistantAppUsage
            .Where(a => a.Month == month)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.CostNanoUsd, costNanoUsd), Ct);
    }
}
