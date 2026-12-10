using System.Net;
using MyTodoApp.Api.IntegrationTests.Assistant.Common;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.Assistant;

namespace MyTodoApp.Api.IntegrationTests.Assistant.ClearConversation;

/// <summary>
/// Endpoint 24, <c>DELETE /api/v1/assistant/conversation</c> (SPEC 11.4). The factory allows nobody to use the
/// assistant, so these tests also show that erasing the chat needs only sign-in.
/// </summary>
public sealed class ClearConversationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => factory.Time.GetUtcNow();

    [Fact]
    public async Task ClearConversation_StoredTurns_Returns204AndTheyAreGone()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, minutesAgo: 10);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Failed, minutesAgo: 5);

        using var response = await client.Http.ClearConversationAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Empty(await client.Http.GetTurnsOkAsync());
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(factory, user.Id));
    }

    [Fact]
    public async Task ClearConversation_NoTurns_Returns204()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.ClearConversationAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task ClearConversation_TurnStillRunning_Returns409AndKeepsEverything()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, minutesAgo: 5);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Running, minutesAgo: 1);

        using var response = await client.Http.ClearConversationAsync();

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("The assistant is still answering.", problem.GetProperty("detail").GetString());
        Assert.Equal(2, (await AssistantApi.TurnIdsOfAsync(factory, user.Id)).Count);
    }

    [Fact]
    public async Task ClearConversation_RunningTurnOlderThanTwoMinutes_Returns204AndClearsIt()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AssistantApi.AddTurnAsync(factory, user.Id, Now, AssistantTurnStatus.Running, minutesAgo: 3);

        using var response = await client.Http.ClearConversationAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(factory, user.Id));
    }

    [Fact]
    public async Task ClearConversation_AnotherUserHasTurns_NeverClearsThem()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        var ownerUser = await owner.RegisterAndLoginAsync(factory);
        var otherUser = await other.RegisterAndLoginAsync(factory);
        var ownerTurn = await AssistantApi.AddTurnAsync(factory, ownerUser.Id, Now);
        await AssistantApi.AddTurnAsync(factory, otherUser.Id, Now);

        using var response = await other.Http.ClearConversationAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await AssistantApi.TurnIdsOfAsync(factory, otherUser.Id));
        Assert.Equal([ownerTurn.Id], await AssistantApi.TurnIdsOfAsync(factory, ownerUser.Id));
    }

    [Fact]
    public async Task ClearConversation_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.ClearConversationAsync();

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
