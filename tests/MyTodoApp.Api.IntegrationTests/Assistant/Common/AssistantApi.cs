using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Domain.Assistant;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Assistant.Common;

/// <summary>
/// Helpers for the assistant endpoints 22 to 25 (SPEC 11.4). Turns and usage can be written straight to the database,
/// so the tests of 23 to 25 need no model.
/// </summary>
public static class AssistantApi
{
    public const string Prefix = "/api/v1/assistant";
    public const string ConversationPath = Prefix + "/conversation";
    public const string StatusPath = Prefix + "/status";
    public const string MessagesPath = Prefix + "/messages";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> GetConversationAsync(this HttpClient client) =>
        client.GetAsync(ConversationPath, Ct);

    public static Task<HttpResponseMessage> ClearConversationAsync(this HttpClient client) =>
        client.DeleteAsync(ConversationPath, Ct);

    public static Task<HttpResponseMessage> GetStatusAsync(this HttpClient client) =>
        client.GetAsync(StatusPath, Ct);

    /// <summary><c>POST /assistant/messages</c> with a valid body; a new <c>clientMessageId</c> unless one is given.</summary>
    public static Task<HttpResponseMessage> SendMessageAsync(
        this HttpClient client,
        string message,
        Guid? clientMessageId = null,
        string timeZone = "UTC",
        CancellationToken? ct = null) =>
        client.PostAsJsonAsync(
            MessagesPath,
            new { clientMessageId = clientMessageId ?? Guid.CreateVersion7(), message, timeZone },
            ct ?? Ct);

    /// <summary><c>POST /assistant/messages</c> with a raw body, so tests can send invalid ones.</summary>
    public static Task<HttpResponseMessage> SendMessageBodyAsync(
        this HttpClient client, string body, string mediaType = "application/json") =>
        client.PostAsync(MessagesPath, new StringContent(body, Encoding.UTF8, mediaType), Ct);

    /// <summary>
    /// The whole event stream of a <c>200</c> answer (SPEC 11.5), asserting its format: every event is exactly one
    /// <c>data:</c> line with JSON, then a blank line; no <c>event:</c> or other lines. Returns the raw JSON texts.
    /// </summary>
    public static async Task<string[]> ReadEventsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(Ct);

        Assert.EndsWith("\n\n", body, StringComparison.Ordinal);
        var events = body[..^2].Split("\n\n");
        Assert.All(events, e =>
        {
            Assert.StartsWith("data: {", e, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', e);
        });
        return events.Select(e => e["data: ".Length..]).ToArray();
    }

    /// <summary>The <c>type</c> of each event, in order.</summary>
    public static string[] Types(IEnumerable<string> events) =>
        events.Select(e =>
        {
            using var document = JsonDocument.Parse(e);
            return document.RootElement.GetProperty("type").GetString()!;
        }).ToArray();

    /// <summary><c>GET /assistant/conversation</c> (asserting <c>200</c>): the <c>turns</c> array as raw JSON.</summary>
    public static async Task<JsonElement[]> GetTurnsOkAsync(this HttpClient client)
    {
        var root = await ReadOkJsonAsync(await client.GetConversationAsync());
        Assert.Equal(["turns"], root.EnumerateObject().Select(p => p.Name));
        return root.GetProperty("turns").EnumerateArray().ToArray();
    }

    /// <summary><c>GET /assistant/status</c> (asserting <c>200</c>) as raw JSON.</summary>
    public static async Task<JsonElement> GetStatusOkAsync(this HttpClient client) =>
        await ReadOkJsonAsync(await client.GetStatusAsync());

    /// <summary>Stores a turn of <paramref name="userId"/> created <paramref name="minutesAgo"/> before <paramref name="now"/>.</summary>
    public static async Task<AssistantTurn> AddTurnAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        DateTimeOffset now,
        AssistantTurnStatus status = AssistantTurnStatus.Completed,
        double minutesAgo = 0,
        string userText = "Hi",
        string assistantText = "Hello",
        IReadOnlyList<string>? actionsDone = null,
        Guid? confirmTaskId = null)
    {
        var turn = AssistantTurn.Start(userId, Guid.CreateVersion7(), userText, now.AddMinutes(-minutesAgo));
        turn.Record(assistantText, actionsDone ?? [], confirmTaskId);
        if (status != AssistantTurnStatus.Running)
        {
            turn.Finish(status);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.AssistantTurns.Add(turn);
        await context.SaveChangesAsync(Ct);
        return turn;
    }

    /// <summary>The ids of the stored turns of <paramref name="userId"/>, read straight from the database.</summary>
    public static async Task<List<Guid>> TurnIdsOfAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantTurns.Where(t => t.UserId == userId).Select(t => t.Id).ToListAsync(Ct);
    }

    /// <summary>Sets what <paramref name="userId"/> used in the month of <paramref name="now"/>, in nano-dollars.</summary>
    public static async Task SetUserUsageAsync(
        WebApplicationFactory<Program> factory, Guid userId, DateTimeOffset now, long costNanoUsd)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var month = AssistantMonth.Of(now);
        context.AssistantUsage.Add(AssistantUsage.Start(userId, now));
        await context.SaveChangesAsync(Ct);
        await context.AssistantUsage
            .Where(u => u.UserId == userId && u.Month == month)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.CostNanoUsd, costNanoUsd), Ct);
    }

    private static async Task<JsonElement> ReadOkJsonAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            return document.RootElement.Clone();
        }
    }
}
