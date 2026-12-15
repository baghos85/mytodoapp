using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Domain.Tasks;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>Helpers for the task endpoints (SPEC 4.6 and 4.7, endpoints 10 to 19).</summary>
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

    /// <summary>
    /// A smart view path (<c>today</c>, <c>upcoming</c>): <paramref name="timeZone"/> is URL-encoded as the frontend
    /// does (<c>Europe%2FParis</c>); <c>null</c> leaves the parameter out.
    /// </summary>
    public static string ViewPath(string view, string? timeZone) =>
        timeZone is null ? $"{Prefix}/{view}" : $"{Prefix}/{view}?timeZone={Uri.EscapeDataString(timeZone)}";

    public static Task<HttpResponseMessage> GetTodayTasksAsync(this HttpClient client, string? timeZone) =>
        client.GetAsync(ViewPath("today", timeZone), Ct);

    public static Task<HttpResponseMessage> GetUpcomingTasksAsync(this HttpClient client, string? timeZone) =>
        client.GetAsync(ViewPath("upcoming", timeZone), Ct);

    public static Task<HttpResponseMessage> GetCompletedTasksAsync(this HttpClient client) =>
        client.GetAsync($"{Prefix}/completed", Ct);

    /// <summary><c>GET /tasks/today?timeZone=</c> (asserting <c>200</c>).</summary>
    public static async Task<TaskCollectionJson> GetTodayTasksOkAsync(this HttpClient client, string timeZone)
    {
        using var response = await client.GetTodayTasksAsync(timeZone);
        return await ReadCollectionOkAsync(response);
    }

    /// <summary><c>GET /tasks/upcoming?timeZone=</c> (asserting <c>200</c>).</summary>
    public static async Task<TaskCollectionJson> GetUpcomingTasksOkAsync(this HttpClient client, string timeZone)
    {
        using var response = await client.GetUpcomingTasksAsync(timeZone);
        return await ReadCollectionOkAsync(response);
    }

    /// <summary><c>GET /tasks/completed</c> (asserting <c>200</c>).</summary>
    public static async Task<TaskCollectionJson> GetCompletedTasksOkAsync(this HttpClient client)
    {
        using var response = await client.GetCompletedTasksAsync();
        return await ReadCollectionOkAsync(response);
    }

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

    /// <summary>Creates a task due <paramref name="dueDate"/> at <paramref name="dueTime"/> (asserting <c>201</c>).</summary>
    public static async Task<TaskJson> CreateTimedTaskOkAsync(
        this HttpClient client,
        Guid listId,
        string title = "Task",
        string dueDate = "2026-12-15",
        string dueTime = "09:30",
        int? durationMinutes = 60)
    {
        using var response = await client.CreateTaskAsync(listId, new { title, dueDate, dueTime, durationMinutes });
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

    private static async Task<TaskCollectionJson> ReadCollectionOkAsync(HttpResponseMessage response)
    {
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

/// <summary>
/// <c>TaskDto</c> as the client sees it (dates, times and enums kept as their JSON strings). The time fields come last
/// with defaults, so tasks without a time can be written as before.
/// </summary>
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
    DateTime UpdatedAt,
    string? DueTime = null,
    int? DurationMinutes = null);

public sealed record TaskCollectionJson(IReadOnlyList<TaskJson> Items, bool Truncated);

/// <summary>
/// A <c>PUT /tasks/{id}</c> body as an app version from before task times sends it (serialised camelCase, <c>null</c>s
/// included): no <c>dueTime</c> or <c>durationMinutes</c>, so the stored values are kept.
/// </summary>
public sealed record UpdateTaskBody(string? Title, string? Notes, string? DueDate, string? Priority, Guid ListId);
