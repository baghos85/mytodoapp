using System.Net;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.UpdateTask;

/// <summary>Endpoint 13, <c>PUT /api/v1/tasks/{taskId}</c> (SPEC 4.6, 5.5).</summary>
public sealed class UpdateTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UpdateTask_AllFields_Returns204AndSavesThem()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id, "Old");
        factory.Time.Advance(TimeSpan.FromMinutes(5));

        using var response = await client.Http.UpdateTaskAsync(
            task.Id, task.ToUpdateBody() with { Title = " New ", Notes = " notes ", DueDate = "2027-01-15", Priority = "low" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Equal(
            task with
            {
                Title = "New",
                Notes = "notes",
                DueDate = "2027-01-15",
                Priority = "low",
                UpdatedAt = factory.Time.GetUtcNow().UtcDateTime,
            },
            updated);
    }

    [Fact]
    public async Task UpdateTask_NullNotesAndDueDate_ClearsThem()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id, "Task", "notes", "2026-12-01", "high");

        using var response = await client.Http.UpdateTaskAsync(task.Id, task.ToUpdateBody() with { Notes = null, DueDate = null });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Null(updated.Notes);
        Assert.Null(updated.DueDate);
        Assert.Equal("high", updated.Priority);
    }

    [Fact]
    public async Task UpdateTask_OtherOwnList_MovesTask()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        var task = await client.Http.CreateTaskOkAsync(inbox.Id);

        using var response = await client.Http.UpdateTaskAsync(task.Id, task.ToUpdateBody() with { ListId = work.Id });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var moved = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Equal(work.Id, moved.ListId);
        Assert.Equal("Work", moved.ListName);
        Assert.Empty((await client.Http.GetListTasksOkAsync(inbox.Id)).Items);
        Assert.Equal([task.Id], (await client.Http.GetListTasksOkAsync(work.Id)).Items.Select(t => t.Id));
    }

    [Fact]
    public async Task UpdateTask_CompletedTask_StaysCompleted()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id);
        (await client.Http.CompleteTaskAsync(task.Id)).Dispose();
        var completed = await client.Http.GetTaskOkAsync(task.Id);
        factory.Time.Advance(TimeSpan.FromMinutes(5));

        using var response = await client.Http.UpdateTaskAsync(task.Id, completed.ToUpdateBody() with { Title = "Edited" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.True(updated.IsCompleted);
        Assert.Equal(completed.CompletedAt, updated.CompletedAt);
        Assert.Equal("Edited", updated.Title);
    }

    [Theory]
    [InlineData("""{"notes": null, "dueDate": null, "priority": "low", "listId": "LIST"}""", "title")]
    [InlineData("""{"title": "  ", "notes": null, "dueDate": null, "priority": "low", "listId": "LIST"}""", "title")]
    [InlineData("""{"title": "Ok", "dueDate": null, "priority": "low", "listId": "LIST"}""", "notes")]
    [InlineData("""{"title": "Ok", "notes": null, "priority": "low", "listId": "LIST"}""", "dueDate")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "listId": "LIST"}""", "priority")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "priority": null, "listId": "LIST"}""", "priority")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "priority": "urgent", "listId": "LIST"}""", "priority")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "priority": "High", "listId": "LIST"}""", "priority")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "priority": "2", "listId": "LIST"}""", "priority")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "priority": "low"}""", "listId")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2026-13-01", "priority": "low", "listId": "LIST"}""", "dueDate")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2100-01-01", "priority": "low", "listId": "LIST"}""", "dueDate")]
    public async Task UpdateTask_MissingOrInvalidProperty_Returns400KeyedByFieldAndChangesNothing(string body, string field)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id, "Keep", "keep notes", "2026-12-01");

        using var response = await client.Http.SendJsonAsync(
            HttpMethod.Put, TasksApi.TaskPath(task.Id), body.Replace("LIST", inbox.Id.ToString()));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal(task, await client.Http.GetTaskOkAsync(task.Id));
    }

    /// <summary>A JSON number fails request binding, so there is no field key (SPEC 4.1, 10.3 Errors; ADR-026).</summary>
    [Fact]
    public async Task UpdateTask_PriorityJsonNumber_Returns400WithoutFieldErrorsAndChangesNothing()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id, "Keep");

        using var response = await client.Http.SendJsonAsync(
            HttpMethod.Put,
            TasksApi.TaskPath(task.Id),
            """{"title": "Ok", "notes": null, "dueDate": null, "priority": 2, "listId": "LIST"}""".Replace("LIST", inbox.Id.ToString()));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.False(problem.TryGetProperty("errors", out _));
        Assert.Equal(task, await client.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task UpdateTask_TitleAndNotesTooLong_Returns400ForBoth()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTaskOkAsync((await client.Http.GetInboxAsync()).Id);

        using var response = await client.Http.UpdateTaskAsync(
            task.Id, task.ToUpdateBody() with { Title = new string('t', 201), Notes = new string('n', 2001) });

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The title must be between 1 and 200 characters."], AuthApi.Errors(problem, "title"));
        Assert.Equal(["The notes must be at most 2000 characters."], AuthApi.Errors(problem, "notes"));
    }

    [Fact]
    public async Task UpdateTask_NewTimeAndDuration_Returns204AndSavesThem()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTaskOkAsync(inbox.Id, "Task", dueDate: "2026-12-15");

        using var response = await client.Http.UpdateTaskAsync(task.Id, WithTime(task, "16:45", 90));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var get = await client.Http.GetTaskAsync(task.Id);
        var json = await TasksApi.ReadJsonAsync(get);
        Assert.Equal("16:45", json.GetProperty("dueTime").GetString());
        Assert.Equal(90, json.GetProperty("durationMinutes").GetInt32());
    }

    /// <summary>App versions from before task times don't send the fields; their edits keep the stored values.</summary>
    [Fact]
    public async Task UpdateTask_BodyWithoutTimeFields_KeepsTimeAndDuration()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var work = await client.Http.CreateListOkAsync("Work");
        var task = await client.Http.CreateTimedTaskOkAsync(inbox.Id);

        using var response = await client.Http.UpdateTaskAsync(
            task.Id, task.ToUpdateBody() with { Title = "Renamed", DueDate = "2026-12-20", ListId = work.Id });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Equal("Renamed", updated.Title);
        Assert.Equal("2026-12-20", updated.DueDate);
        Assert.Equal("09:30", updated.DueTime);
        Assert.Equal(60, updated.DurationMinutes);
    }

    [Fact]
    public async Task UpdateTask_NullTimeAndDuration_ClearsThemAndKeepsDate()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTimedTaskOkAsync((await client.Http.GetInboxAsync()).Id);

        using var response = await client.Http.UpdateTaskAsync(task.Id, WithTime(task, null, null));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Equal("2026-12-15", updated.DueDate);
        Assert.Null(updated.DueTime);
        Assert.Null(updated.DurationMinutes);
    }

    [Fact]
    public async Task UpdateTask_NullDurationOnly_ClearsDurationAndKeepsTime()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTimedTaskOkAsync((await client.Http.GetInboxAsync()).Id);

        using var response = await client.Http.UpdateTaskAsync(
            task.Id, new { task.Title, task.Notes, task.DueDate, task.Priority, task.ListId, durationMinutes = (int?)null });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Equal("09:30", updated.DueTime);
        Assert.Null(updated.DurationMinutes);
    }

    /// <summary>The clear cascade (SPEC 4.6 (13)): clearing the date clears a time and duration the body leaves out.</summary>
    [Fact]
    public async Task UpdateTask_NullDueDateWithoutTimeFields_Returns204AndClearsAllThree()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTimedTaskOkAsync((await client.Http.GetInboxAsync()).Id);

        using var response = await client.Http.UpdateTaskAsync(task.Id, task.ToUpdateBody() with { DueDate = null });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Null(updated.DueDate);
        Assert.Null(updated.DueTime);
        Assert.Null(updated.DurationMinutes);
    }

    /// <summary>The clear cascade (SPEC 4.6 (13)): clearing the time clears a duration the body leaves out.</summary>
    [Fact]
    public async Task UpdateTask_NullTimeWithoutDuration_Returns204AndClearsBoth()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var task = await client.Http.CreateTimedTaskOkAsync((await client.Http.GetInboxAsync()).Id);

        using var response = await client.Http.UpdateTaskAsync(
            task.Id, new { task.Title, task.Notes, task.DueDate, task.Priority, task.ListId, dueTime = (string?)null });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var updated = await client.Http.GetTaskOkAsync(task.Id);
        Assert.Equal("2026-12-15", updated.DueDate);
        Assert.Null(updated.DueTime);
        Assert.Null(updated.DurationMinutes);
    }

    [Theory]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": null, "dueTime": "09:30", "priority": "low", "listId": "LIST"}""", "dueTime", "A time needs a due date.")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2026-12-15", "dueTime": null, "durationMinutes": 30, "priority": "low", "listId": "LIST"}""", "durationMinutes", "A duration needs a time.")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2026-12-15", "dueTime": "9:30", "priority": "low", "listId": "LIST"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2026-12-15", "dueTime": "12:00:30", "priority": "low", "listId": "LIST"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2026-12-15", "durationMinutes": 1441, "priority": "low", "listId": "LIST"}""", "durationMinutes", "The duration must be between 5 minutes and 24 hours.")]
    [InlineData("""{"title": "Ok", "notes": null, "dueDate": "2026-12-15", "durationMinutes": 4, "priority": "low", "listId": "LIST"}""", "durationMinutes", "The duration must be between 5 minutes and 24 hours.")]
    public async Task UpdateTask_InvalidTimeOrDuration_Returns400KeyedByFieldAndChangesNothing(string body, string field, string message)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var task = await client.Http.CreateTimedTaskOkAsync(inbox.Id, "Keep");

        using var response = await client.Http.SendJsonAsync(
            HttpMethod.Put, TasksApi.TaskPath(task.Id), body.Replace("LIST", inbox.Id.ToString()));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal([message], AuthApi.Errors(problem, field));
        Assert.Equal(task, await client.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task UpdateTask_AnotherUsersTimedTask_Returns404AndKeepsItsTime()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTimedTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");
        var otherInbox = await other.Http.GetInboxAsync();

        using var response = await other.Http.UpdateTaskAsync(
            task.Id, WithTime(task with { ListId = otherInbox.Id }, null, null));

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        using var get = await other.Http.GetTaskAsync(task.Id);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(task, await owner.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task UpdateTask_UnknownTask_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.UpdateTaskAsync(
            Guid.CreateVersion7(), new UpdateTaskBody("Task", null, null, "medium", inbox.Id));

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateTask_AnotherUsersTask_Returns404AndChangesNothing()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Secret");
        var otherInbox = await other.Http.GetInboxAsync();

        using var response = await other.Http.UpdateTaskAsync(
            task.Id, new UpdateTaskBody("Hacked", null, null, "high", otherInbox.Id));

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Task not found.", problem.GetProperty("detail").GetString());
        Assert.Equal(task, await owner.Http.GetTaskOkAsync(task.Id));
    }

    [Fact]
    public async Task UpdateTask_TargetListOfAnotherUser_Returns404ListNotFoundAndKeepsTask()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var task = await owner.Http.CreateTaskOkAsync((await owner.Http.GetInboxAsync()).Id, "Mine");
        var otherInbox = await other.Http.GetInboxAsync();

        using var response = await owner.Http.UpdateTaskAsync(task.Id, task.ToUpdateBody() with { ListId = otherInbox.Id });

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
        Assert.Equal(task, await owner.Http.GetTaskOkAsync(task.Id));
        Assert.Empty((await other.Http.GetListTasksOkAsync(otherInbox.Id, "all")).Items);
    }

    [Fact]
    public async Task UpdateTask_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.UpdateTaskAsync(
            Guid.CreateVersion7(), new UpdateTaskBody("Task", null, null, "medium", Guid.CreateVersion7()));

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    /// <summary>A complete <c>PUT</c> body from <paramref name="task"/> that also sends <c>dueTime</c> and <c>durationMinutes</c>.</summary>
    private static object WithTime(TaskJson task, string? dueTime, int? durationMinutes) =>
        new { task.Title, task.Notes, task.DueDate, task.Priority, task.ListId, dueTime, durationMinutes };
}
