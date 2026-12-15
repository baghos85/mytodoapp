using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MyTodoApp.Api.IntegrationTests.Common;

namespace MyTodoApp.Api.IntegrationTests.Tasks.CreateTask;

/// <summary>Endpoint 11, <c>POST /api/v1/task-lists/{listId}/tasks</c> (SPEC 4.6, 5.5).</summary>
public sealed class CreateTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateTask_TitleOnly_Returns201WithLocationAndDefaults()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.CreateTaskAsync(inbox.Id, new { title = "  Buy milk " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var task = await response.Content.ReadFromJsonAsync<TaskJson>(Ct);
        Assert.NotNull(task);
        Assert.Equal($"/api/v1/tasks/{task.Id}", response.Headers.Location?.OriginalString);
        var now = factory.Time.GetUtcNow().UtcDateTime;
        Assert.Equal(
            new TaskJson(task.Id, inbox.Id, "Inbox", "Buy milk", null, null, "medium", false, null, now, now),
            task);

        using var get = await client.Http.GetAsync(response.Headers.Location, Ct);
        Assert.Equal(task, await get.Content.ReadFromJsonAsync<TaskJson>(Ct));
    }

    [Fact]
    public async Task CreateTask_AllFields_Returns201WithThem()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var list = await client.Http.CreateListOkAsync("Work");

        var task = await client.Http.CreateTaskOkAsync(list.Id, "Report", " Q4 numbers ", "2026-12-24", "high");

        Assert.Equal("Work", task.ListName);
        Assert.Equal(list.Id, task.ListId);
        Assert.Equal("Q4 numbers", task.Notes);
        Assert.Equal("2026-12-24", task.DueDate);
        Assert.Equal("high", task.Priority);
        Assert.Equal(1, (await client.Http.GetListsOkAsync()).Single(l => l.Id == list.Id).OpenTaskCount);
    }

    [Theory]
    [InlineData("2000-01-01")]
    [InlineData("2099-12-31")]
    [InlineData("2020-02-29")]
    public async Task CreateTask_DueDateInRange_Returns201(string dueDate)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        var task = await client.Http.CreateTaskOkAsync(inbox.Id, dueDate: dueDate, priority: "low");

        Assert.Equal(dueDate, task.DueDate);
        Assert.Equal("low", task.Priority);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("\n\t")]
    [InlineData("")]
    public async Task CreateTask_BlankNotes_StoresNull(string notes)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        var task = await client.Http.CreateTaskOkAsync(inbox.Id, notes: notes);

        Assert.Null(task.Notes);
        Assert.Null((await TasksApi.FindTaskAsync(factory, task.Id))?.Notes);
    }

    [Theory]
    [InlineData("""{}""", "title", "The title must be between 1 and 200 characters.")]
    [InlineData("""{"title": null}""", "title", "The title must be between 1 and 200 characters.")]
    [InlineData("""{"title": ""}""", "title", "The title must be between 1 and 200 characters.")]
    [InlineData("""{"title": "   "}""", "title", "The title must be between 1 and 200 characters.")]
    [InlineData("""{"title": "Ok", "dueDate": "1999-12-31"}""", "dueDate", "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.")]
    [InlineData("""{"title": "Ok", "dueDate": "2100-01-01"}""", "dueDate", "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-02-30"}""", "dueDate", "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.")]
    [InlineData("""{"title": "Ok", "dueDate": "27/11/2026"}""", "dueDate", "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-11-27T00:00:00Z"}""", "dueDate", "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.")]
    [InlineData("""{"title": "Ok", "dueDate": ""}""", "dueDate", "The due date must be a date (YYYY-MM-DD) between 2000-01-01 and 2099-12-31.")]
    [InlineData("""{"title": "Ok", "priority": "urgent"}""", "priority", "The priority must be low, medium or high.")]
    [InlineData("""{"title": "Ok", "priority": "2"}""", "priority", "The priority must be low, medium or high.")]
    [InlineData("""{"title": "Ok", "priority": "High"}""", "priority", "The priority must be low, medium or high.")]
    [InlineData("""{"title": "Ok", "priority": "MEDIUM"}""", "priority", "The priority must be low, medium or high.")]
    [InlineData("""{"title": "Ok", "priority": ""}""", "priority", "The priority must be low, medium or high.")]
    public async Task CreateTask_InvalidField_Returns400KeyedByField(string body, string field, string message)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.SendJsonAsync(HttpMethod.Post, TasksApi.ListTasksPath(inbox.Id), body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal([message], AuthApi.Errors(problem, field));
        Assert.Empty((await client.Http.GetListTasksOkAsync(inbox.Id, "all")).Items);
    }

    [Fact]
    public async Task CreateTask_TimeAndDuration_Returns201WithTimeAsHourMinute()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.CreateTaskAsync(
            inbox.Id, new { title = "Dentist", dueDate = "2026-12-24", dueTime = "09:05", durationMinutes = 45 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await TasksApi.ReadJsonAsync(response);
        Assert.Equal("09:05", json.GetProperty("dueTime").GetString());
        Assert.Equal(45, json.GetProperty("durationMinutes").GetInt32());
        var stored = await TasksApi.FindTaskAsync(factory, json.GetProperty("id").GetGuid());
        Assert.Equal(new TimeOnly(9, 5), stored?.DueTime);
        Assert.Equal(45, stored?.DurationMinutes);

        using var get = await client.Http.GetTaskAsync(json.GetProperty("id").GetGuid());
        var fetched = await TasksApi.ReadJsonAsync(get);
        Assert.Equal("09:05", fetched.GetProperty("dueTime").GetString());
        Assert.Equal(45, fetched.GetProperty("durationMinutes").GetInt32());
    }

    [Fact]
    public async Task CreateTask_NoTime_ReturnsNullTimeAndDurationProperties()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.CreateTaskAsync(inbox.Id, new { title = "Task", dueDate = "2026-12-24" });

        var json = await TasksApi.ReadJsonAsync(response);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("dueTime").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("durationMinutes").ValueKind);
    }

    [Theory]
    [InlineData("00:00")]
    [InlineData("23:59")]
    public async Task CreateTask_TimeAtDayBoundary_Returns201(string dueTime)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        var task = await client.Http.CreateTimedTaskOkAsync(inbox.Id, dueTime: dueTime, durationMinutes: 1440);

        Assert.Equal(dueTime, task.DueTime);
        Assert.Equal(1440, task.DurationMinutes);
    }

    [Theory]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "9:30"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "24:00"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "09:60"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "09:30:00"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": " 09:30"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "9:30 PM"}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": ""}""", "dueTime", "The time must be HH:mm (24-hour).")]
    [InlineData("""{"title": "Ok", "dueTime": "09:30"}""", "dueTime", "A time needs a due date.")]
    [InlineData("""{"title": "Ok", "dueDate": null, "dueTime": "09:30"}""", "dueTime", "A time needs a due date.")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "durationMinutes": 30}""", "durationMinutes", "A duration needs a time.")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "09:30", "durationMinutes": 4}""", "durationMinutes", "The duration must be between 5 minutes and 24 hours.")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "09:30", "durationMinutes": 1441}""", "durationMinutes", "The duration must be between 5 minutes and 24 hours.")]
    [InlineData("""{"title": "Ok", "dueDate": "2026-12-24", "dueTime": "09:30", "durationMinutes": -5}""", "durationMinutes", "The duration must be between 5 minutes and 24 hours.")]
    public async Task CreateTask_InvalidTimeOrDuration_Returns400KeyedByField(string body, string field, string message)
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.SendJsonAsync(HttpMethod.Post, TasksApi.ListTasksPath(inbox.Id), body);

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(p => p.Name));
        Assert.Equal([message], AuthApi.Errors(problem, field));
        Assert.Empty((await client.Http.GetListTasksOkAsync(inbox.Id, "all")).Items);
    }

    /// <summary>A JSON number fails request binding, so there is no field key (SPEC 4.1, 10.3 Errors; ADR-026).</summary>
    [Fact]
    public async Task CreateTask_PriorityJsonNumber_Returns400WithoutFieldErrors()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.SendJsonAsync(
            HttpMethod.Post, TasksApi.ListTasksPath(inbox.Id), """{"title": "Ok", "priority": 2}""");

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.False(problem.TryGetProperty("errors", out _));
        Assert.Empty((await client.Http.GetListTasksOkAsync(inbox.Id, "all")).Items);
    }

    [Fact]
    public async Task CreateTask_TitleTooLong_Returns400TitleError()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.CreateTaskAsync(inbox.Id, new { title = new string('a', 201) });

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The title must be between 1 and 200 characters."], AuthApi.Errors(problem, "title"));
    }

    [Fact]
    public async Task CreateTask_MaxLengthsWithSurroundingSpaces_Returns201()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();
        var title = new string('t', 200);
        var notes = new string('n', 2000);

        var task = await client.Http.CreateTaskOkAsync(inbox.Id, $"  {title}  ", $"  {notes}  ");

        Assert.Equal(title, task.Title);
        Assert.Equal(notes, task.Notes);
    }

    [Fact]
    public async Task CreateTask_NotesTooLong_Returns400NotesError()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);
        var inbox = await client.Http.GetInboxAsync();

        using var response = await client.Http.CreateTaskAsync(inbox.Id, new { title = "Ok", notes = new string('n', 2001) });

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["The notes must be at most 2000 characters."], AuthApi.Errors(problem, "notes"));
    }

    [Fact]
    public async Task CreateTask_UnknownList_Returns404()
    {
        using var client = factory.CreateCookieClient();
        await client.RegisterAndLoginAsync(factory);

        using var response = await client.Http.CreateTaskAsync(Guid.CreateVersion7(), new { title = "Task" });

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task CreateTask_AnotherUsersList_Returns404AndCreatesNothing()
    {
        using var owner = factory.CreateCookieClient();
        using var other = factory.CreateCookieClient();
        await owner.RegisterAndLoginAsync(factory);
        await other.RegisterAndLoginAsync(factory);
        var ownerInbox = await owner.Http.GetInboxAsync();

        using var response = await other.Http.CreateTaskAsync(ownerInbox.Id, new { title = "Sneaky" });

        var problem = await AuthApi.ReadProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("List not found.", problem.GetProperty("detail").GetString());
        Assert.Empty((await owner.Http.GetListTasksOkAsync(ownerInbox.Id, "all")).Items);
    }

    [Fact]
    public async Task CreateTask_Anonymous_Returns401()
    {
        using var client = factory.CreateCookieClient();

        using var response = await client.Http.CreateTaskAsync(Guid.CreateVersion7(), new { title = "Task" });

        await AuthApi.ReadProblemAsync(response, HttpStatusCode.Unauthorized);
    }
}
