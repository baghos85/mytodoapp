using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>Helpers for the task-list endpoints (SPEC 4.5, endpoints 5 to 9).</summary>
public static class TaskListsApi
{
    public const string Prefix = "/api/v1/task-lists";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string ListPath(Guid listId) => $"{Prefix}/{listId}";

    public static Task<HttpResponseMessage> GetListsAsync(this HttpClient client) => client.GetAsync(Prefix, Ct);

    public static Task<HttpResponseMessage> GetListAsync(this HttpClient client, Guid listId) =>
        client.GetAsync(ListPath(listId), Ct);

    public static Task<HttpResponseMessage> CreateListAsync(this HttpClient client, string? name) =>
        client.PostAsJsonAsync(Prefix, new { name }, Ct);

    public static Task<HttpResponseMessage> RenameListAsync(this HttpClient client, Guid listId, string? name) =>
        client.PutAsJsonAsync(ListPath(listId), new { name }, Ct);

    public static Task<HttpResponseMessage> DeleteListAsync(this HttpClient client, Guid listId) =>
        client.DeleteAsync(ListPath(listId), Ct);

    /// <summary>Sends a raw JSON body (e.g. a body without <c>name</c>).</summary>
    public static Task<HttpResponseMessage> SendJsonAsync(this HttpClient client, HttpMethod method, string path, string json) =>
        client.SendAsync(
            new HttpRequestMessage(method, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") },
            Ct);

    /// <summary>Creates a list through the API (asserting <c>201</c>) and returns it.</summary>
    public static async Task<TaskListJson> CreateListOkAsync(this HttpClient client, string name)
    {
        using var response = await client.CreateListAsync(name);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskListJson>(Ct))!;
    }

    /// <summary><c>GET /task-lists</c> (asserting <c>200</c>).</summary>
    public static async Task<IReadOnlyList<TaskListJson>> GetListsOkAsync(this HttpClient client)
    {
        using var response = await client.GetListsAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskListCollectionJson>(Ct))!.Items;
    }

    public static async Task<TaskListJson> GetInboxAsync(this HttpClient client) =>
        Assert.Single(await client.GetListsOkAsync(), l => l.IsDefault);

    /// <summary>Adds tasks straight to the database (the task endpoints are a later issue).</summary>
    public static async Task AddTasksAsync(ApiFactory factory, Guid userId, Guid listId, int open, int completed)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = factory.Time.GetUtcNow();
        for (var i = 0; i < open + completed; i++)
        {
            var task = TodoTask.Create(userId, listId, $"Task {i}", null, null, TaskPriority.Medium, now);
            if (i >= open)
            {
                task.Complete(now);
            }

            context.Tasks.Add(task);
        }

        await context.SaveChangesAsync(Ct);
    }

    public static async Task<TaskList?> FindListAsync(ApiFactory factory, Guid listId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.TaskLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == listId, Ct);
    }

    public static async Task<int> CountTasksAsync(ApiFactory factory, Guid listId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Tasks.CountAsync(t => t.ListId == listId, Ct);
    }
}

/// <summary><c>TaskListDto</c> as the client sees it.</summary>
public sealed record TaskListJson(
    Guid Id,
    string Name,
    bool IsDefault,
    int OpenTaskCount,
    int CompletedTaskCount,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record TaskListCollectionJson(IReadOnlyList<TaskListJson> Items);
