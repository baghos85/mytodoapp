using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.TaskLists.CreateTaskList;

/// <summary>Endpoint 7, <c>POST /api/v1/task-lists</c> (SPEC 4.5, 5.5).</summary>
public sealed class CreateTaskListTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string LengthMessage = "The name must be between 1 and 100 characters.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateList_ValidName_Returns201WithLocationAndDto()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateListAsync("  Groceries ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<TaskListJson>(Ct);
        Assert.NotNull(list);
        Assert.Equal($"/api/v1/task-lists/{list.Id}", response.Headers.Location?.OriginalString);
        var now = factory.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(new TaskListJson(list.Id, "Groceries", false, 0, 0, now, now), list);

        using var get = await client.Http.GetAsync(response.Headers.Location, Ct);
        Assert.Equal(list, await get.Content.ReadFromJsonAsync<TaskListJson>(Ct));
    }

    [Fact]
    public async Task CreateList_ValidName_ReturnsZeroCountsUnderContractFieldNames()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateListAsync("Groceries");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(
            ["id", "name", "isDefault", "openTaskCount", "completedTaskCount", "createdAt", "updatedAt"],
            body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(0, body.RootElement.GetProperty("openTaskCount").GetInt32());
        Assert.Equal(0, body.RootElement.GetProperty("completedTaskCount").GetInt32());
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"name": null}""")]
    [InlineData("""{"name": ""}""")]
    [InlineData("""{"name": "   "}""")]
    public async Task CreateList_MissingOrBlankName_Returns400NameError(string body)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.SendJsonAsync(HttpMethod.Post, TaskListsApi.Prefix, body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["name"], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal([LengthMessage], AuthApi.Errors(problem, "name"));
        Assert.Single(await client.Http.GetListsOkAsync());
    }

    [Fact]
    public async Task CreateList_NameTooLongAfterTrim_Returns400NameError()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateListAsync(new string('a', 101));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([LengthMessage], AuthApi.Errors(problem, "name"));
    }

    [Fact]
    public async Task CreateList_100CharsWithSurroundingSpaces_Returns201()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var name = new string('a', 100);

        var list = await client.Http.CreateListOkAsync("  " + name + "  ");

        Assert.Equal(name, list.Name);
    }

    [Theory]
    [InlineData("Work")]
    [InlineData("WORK")]
    [InlineData("  work  ")]
    [InlineData("inbox")]
    public async Task CreateList_NameAlreadyUsedInAnyCasing_Returns409(string name)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        await client.Http.CreateListOkAsync("Work");

        using var response = await client.Http.CreateListAsync(name);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("A list with this name already exists.", problem.GetProperty("detail").GetString());
        Assert.Equal(2, (await client.Http.GetListsOkAsync()).Count);
    }

    [Fact]
    public async Task CreateList_101stList_Returns409LimitReached()
    {
        using var client = factory.CreateCookieClient();
        var user = await client.RegisterAndLoginAsync(factory);
        await AddListsAsync(user.Id, TaskList.MaxListsPerUser - 2);
        await client.Http.CreateListOkAsync("Number 100");

        using var response = await client.Http.CreateListAsync("Number 101");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("You can have at most 100 lists.", problem.GetProperty("detail").GetString());
        Assert.Equal(100, (await client.Http.GetListsOkAsync()).Count);
    }

    [Fact]
    public async Task CreateList_NameUsedByAnotherUser_Returns201AndOtherUserDoesNotSeeIt()
    {
        using var first = factory.CreateCookieClient();
        using var second = factory.CreateCookieClient();
        await first.RegisterAndLoginAsync(factory);
        await second.RegisterAndLoginAsync(factory);
        var firstList = await first.Http.CreateListOkAsync("Work");

        var secondList = await second.Http.CreateListOkAsync("Work");

        Assert.NotEqual(firstList.Id, secondList.Id);
        Assert.DoesNotContain(await first.Http.GetListsOkAsync(), l => l.Id == secondList.Id);
        Assert.DoesNotContain(await second.Http.GetListsOkAsync(), l => l.Id == firstList.Id);
    }

    [Fact]
    public async Task CreateList_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.CreateListAsync("Work");

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    private async Task AddListsAsync(Guid userId, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        for (var i = 1; i <= count; i++)
        {
            context.TaskLists.Add(TaskList.Create(userId, $"List {i:D3}", factory.Time.GetUtcNow()));
        }

        await context.SaveChangesAsync(Ct);
        Assert.Equal(count + 1, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
    }
}
