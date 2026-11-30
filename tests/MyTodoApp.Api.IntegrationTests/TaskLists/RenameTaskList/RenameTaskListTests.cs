using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.TaskLists.RenameTaskList;

/// <summary>Endpoint 8, <c>PUT /api/v1/task-lists/{listId}</c> (SPEC 4.5, 5.5).</summary>
public sealed class RenameTaskListTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RenameList_OwnList_Returns204AndSavesTrimmedNameAndUpdatedAt()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");
        factory.Time.Advance(TimeSpan.FromMinutes(10));

        using var response = await client.Http.RenameListAsync(list.Id, "  Office ");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        var renamed = Assert.Single(await client.Http.GetListsOkAsync(), l => l.Id == list.Id);
        Assert.Equal("Office", renamed.Name);
        Assert.Equal(list.CreatedAt, renamed.CreatedAt);
        Assert.Equal(factory.Time.GetUtcNow().UtcDateTime, renamed.UpdatedAt);
    }

    [Fact]
    public async Task RenameList_SameNameInOtherCasing_Returns204()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");

        using var response = await client.Http.RenameListAsync(list.Id, "WORK");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("WORK", (await TaskListsApi.FindListAsync(factory, list.Id))?.Name);
    }

    [Fact]
    public async Task RenameList_ListDeletedOnAnotherDeviceMeanwhile_Returns404()
    {
        var race = new ConcurrentWriteInterceptor(
            factory.ConnectionString,
            sql => sql.StartsWith("UPDATE [TaskLists]", StringComparison.Ordinal));
        await using var host = race.CreateHost(factory);
        using var client = host.CreateCookieClient(factory.Time);
        await client.RegisterAndLoginAsync(host);
        var list = await client.Http.CreateListOkAsync("Work");
        race.Sql = $"DELETE FROM TaskLists WHERE Id = '{list.Id}'";

        using var response = await client.Http.RenameListAsync(list.Id, "Office");

        Assert.Equal(1, race.Fired);
        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
        Assert.Null(await TaskListsApi.FindListAsync(factory, list.Id));
    }

    [Theory]
    [InlineData("Groceries")]
    [InlineData("groceries")]
    [InlineData("INBOX")]
    public async Task RenameList_NameUsedByAnotherOwnList_Returns409(string name)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");
        await client.Http.CreateListOkAsync("Groceries");

        using var response = await client.Http.RenameListAsync(list.Id, name);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("A list with this name already exists.", problem.GetProperty("detail").GetString());
        Assert.Equal("Work", (await TaskListsApi.FindListAsync(factory, list.Id))?.Name);
    }

    [Fact]
    public async Task RenameList_Inbox_Returns409()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.RenameListAsync(inbox.Id, "Renamed");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("The Inbox list cannot be renamed.", problem.GetProperty("detail").GetString());
        Assert.Equal("Inbox", (await TaskListsApi.FindListAsync(factory, inbox.Id))?.Name);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"name": "  "}""")]
    public async Task RenameList_BlankName_Returns400NameError(string body)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");

        using var response = await client.Http.SendJsonAsync(HttpMethod.Put, TaskListsApi.ListPath(list.Id), body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The name must be between 1 and 100 characters."], AuthApi.Errors(problem, "name"));
    }

    [Fact]
    public async Task RenameList_TooLongName_Returns400NameError()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");

        using var response = await client.Http.RenameListAsync(list.Id, new string('a', 101));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The name must be between 1 and 100 characters."], AuthApi.Errors(problem, "name"));
    }

    [Fact]
    public async Task RenameList_UnknownId_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.RenameListAsync(Guid.CreateVersion7(), "Work");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RenameList_AnotherUsersList_Returns404AndKeepsName()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var secret = await owner.Http.CreateListOkAsync("Secret");
        var ownerInbox = await owner.Http.GetInboxAsync();

        using var forList = await other.Http.RenameListAsync(secret.Id, "Mine now");
        using var forInbox = await other.Http.RenameListAsync(ownerInbox.Id, "Mine now");

        var problem = await AuthApi.ReadProblemAsync(forList, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
        await AuthApi.ReadProblemAsync(forInbox, HttpStatusCode.NotFound);
        Assert.Equal("Secret", (await TaskListsApi.FindListAsync(factory, secret.Id))?.Name);
    }

    [Fact]
    public async Task RenameList_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.RenameListAsync(Guid.CreateVersion7(), "Work");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
