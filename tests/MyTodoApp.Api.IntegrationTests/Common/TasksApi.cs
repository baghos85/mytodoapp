using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>Helpers for the task endpoints (SPEC 4.6, endpoints 10 to 16).</summary>
public static class TasksApi
{
    public const string Prefix = "/api/v1/tasks";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string TaskPath(Guid taskId) => $"{Prefix}/{taskId}";

    public static string ListTasksPath(Guid listId, string? status = null) =>
        status is null ? $"{TaskListsApi.Prefix}/{listId}/tasks" : $"{TaskListsApi.Prefix}/{listId}/tasks?status={status}";

    public static Task<HttpResponseMessage> GetListTasksAsync(this HttpClient client, Guid listId, string? status = null) =>
        client.GetAsync(ListTasksPath(listId, status), Ct);

    public static Task<HttpResponseMessage> CreateTaskAsync(this HttpClient client, Guid listId, object body) =>
        client.PostAsJsonAsync(ListTasksPath(listId), body, Ct);

    public static Task<HttpResponseMessage> GetTaskAsync(this HttpClient client, Guid taskId) =>
        client.GetAsync(TaskPath(taskId), Ct);

    public static Task<HttpResponseMessage> UpdateTaskAsync(this HttpClient client, Guid taskId, object body) =>
        client.PutAsJsonAsync(TaskPath(taskId), body, Ct);

    public static Task<HttpResponseMessage> DeleteTaskAsync(this HttpClient client, Guid taskId) =>
        client.DeleteAsync(TaskPath(taskId), Ct);

    public static Task<HttpResponseMessage> CompleteTaskAsync(this HttpClient client, Guid taskId) =>
        client.PostAsync($"{TaskPath(taskId)}/complete", content: null, Ct);

    public static Task<HttpResponseMessage> UncompleteTaskAsync(this HttpClient client, Guid taskId) =>
        client.PostAsync($"{TaskPath(taskId)}/uncomplete", content: null, Ct);

    /// <summary>Creates a task through the API (asserting <c>201</c>) and returns it.</summary>
    public static async Task<TaskJson> CreateTaskOkAsync(
        this HttpClient client,
        Guid listId,
        string title = "Task",
        string? notes = null,
        string? dueDate = null,
        string? priority = null)
    {
        using var response = await client.CreateTaskAsync(listId, new { title, notes, dueDate, priority });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskJson>(Ct))!;
    }

    /// <summary><c>GET /tasks/{id}</c> (asserting <c>200</c>).</summary>
    public static async Task<TaskJson> GetTaskOkAsync(this HttpClient client, Guid taskId)
    {
        using var response = await client.GetTaskAsync(taskId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskJson>(Ct))!;
    }

    /// <summary><c>GET /task-lists/{listId}/tasks</c> (asserting <c>200</c>).</summary>
    public static async Task<TaskCollectionJson> GetListTasksOkAsync(this HttpClient client, Guid listId, string? status = null)
    {
        using var response = await client.GetListTasksAsync(listId, status);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskCollectionJson>(Ct))!;
    }

    /// <summary>A complete <c>PUT</c> body from <paramref name="task"/>; override fields with a <c>with</c> expression.</summary>
    public static UpdateTaskBody ToUpdateBody(this TaskJson task) =>
        new(task.Title, task.Notes, task.DueDate, task.Priority, task.ListId);

    public static async Task<TodoTask?> FindTaskAsync(ApiFactory factory, Guid taskId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Tasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId, Ct);
    }

    /// <summary>The response body as raw JSON, to assert wire formats.</summary>
    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return document.RootElement.Clone();
    }
}

/// <summary><c>TaskDto</c> as the client sees it (dates and enums kept as their JSON strings).</summary>
public sealed record TaskJson(
    Guid Id,
    Guid ListId,
    string ListName,
    string Title,
    string? Notes,
    string? DueDate,
    string Priority,
    bool IsCompleted,
    DateTime? CompletedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record TaskCollectionJson(IReadOnlyList<TaskJson> Items, bool Truncated);

/// <summary>A complete <c>PUT /tasks/{id}</c> body (serialised camelCase, <c>null</c>s included).</summary>
public sealed record UpdateTaskBody(string? Title, string? Notes, string? DueDate, string? Priority, Guid ListId);
