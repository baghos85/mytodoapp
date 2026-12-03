using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class TaskToolsTests : IDisposable
{
    // "Now" is FixedTimeProvider.DefaultUtcNow: 2026-11-27 09:30 UTC.
    private static readonly DateOnly Today = new(2026, 11, 27);

    // Any well-formed id: the bad-value checks run before the task is read.
    private const string AnyId = "01900000-0000-7000-8000-000000000000";

    private readonly SqliteTestDatabase _database = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task GetLists_UserHasLists_ReturnsThemInboxFirst()
    {
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(userId, "Groceries", Ct);

        var result = Assert.IsType<ListsResult>(await RunAsync(userId, t => t.GetListsAsync(Ct)));

        Assert.Equal(["Inbox", "Groceries"], result.Lists.Select(l => l.Name));
        Assert.Equal([true, false], result.Lists.Select(l => l.IsInbox));
    }

    [Fact]
    public async Task GetLists_AnotherUsersLists_AreNotReturned()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(otherUserId, "Secret", Ct);

        var result = Assert.IsType<ListsResult>(await RunAsync(userId, t => t.GetListsAsync(Ct)));

        var inbox = Assert.Single(result.Lists);
        Assert.Equal("Inbox", inbox.Name);
    }

    [Fact]
    public async Task GetTasks_Today_ReturnsOnlyTasksDueToday()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Pay rent", dueDate: Today);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Later", dueDate: Today.AddDays(1));

        var result = Assert.IsType<TasksResult>(await RunAsync(userId, t => t.GetTasksAsync("today", ct: Ct)));

        var task = Assert.Single(result.Tasks);
        Assert.Equal("Pay rent", task.Title);
        Assert.Equal(Today, task.DueDate);
        Assert.Equal("medium", task.Priority);
        Assert.Equal("Inbox", task.List);
        Assert.False(result.More);
    }

    [Theory]
    [InlineData("upcoming", "Later")]
    [InlineData("completed", "Done")]
    public async Task GetTasks_OtherViews_ReturnTheirTasks(string view, string expected)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Later", dueDate: Today.AddDays(1));
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Done", completed: true);

        var result = Assert.IsType<TasksResult>(await RunAsync(userId, t => t.GetTasksAsync(view, ct: Ct)));

        Assert.Equal([expected], result.Tasks.Select(t => t.Title));
    }

    [Fact]
    public async Task GetTasks_List_ReturnsOpenTasksWithoutDateToo()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Someday");
        await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Done", completed: true);

        var result = Assert.IsType<TasksResult>(
            await RunAsync(userId, t => t.GetTasksAsync("list", inbox.Id.ToString(), Ct)));

        Assert.Equal(["Someday"], result.Tasks.Select(t => t.Title));
    }

    [Fact]
    public async Task GetTasks_AnotherUsersList_IsNotFound()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherUserId, Ct);

        var result = await RunAsync(userId, t => t.GetTasksAsync("list", otherInbox.Id.ToString(), Ct));

        Assert.Equal(new ToolError("List not found."), result);
    }

    [Theory]
    [InlineData(null, null, "view must be today, upcoming, completed or list.")]
    [InlineData("tomorrow", null, "view must be today, upcoming, completed or list.")]
    [InlineData("list", null, "listId is missing or not an id.")]
    [InlineData("list", "Groceries", "listId is missing or not an id.")]
    public async Task GetTasks_BadValues_ReturnAShortError(string? view, string? listId, string error)
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.GetTasksAsync(view, listId, Ct));

        Assert.Equal(new ToolError(error), result);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    public async Task GetTasks_ManyTasks_ReturnsAtMost50AndSaysIfThereAreMore(int count, bool more)
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        for (var i = 0; i < count; i++)
        {
            await _database.AddTaskAsync(userId, inbox.Id, Ct, title: $"Task {i}");
        }

        var result = Assert.IsType<TasksResult>(
            await RunAsync(userId, t => t.GetTasksAsync("list", inbox.Id.ToString(), Ct)));

        Assert.Equal(50, result.Tasks.Count);
        Assert.Equal(more, result.More);
    }

    [Fact]
    public async Task EachTool_Runs_ReportsItsOwnName()
    {
        var userId = await _database.AddUserAsync(Ct);

        var events = new List<AssistantEvent>();
        await RunAsync(userId, t => t.GetListsAsync(Ct), events);
        await RunAsync(userId, t => t.GetTasksAsync("today", ct: Ct), events);

        Assert.Equal(
            [new ToolCalledEvent("get_lists", "succeeded"), new ToolCalledEvent("get_tasks", "succeeded")],
            events);
    }

    [Fact]
    public async Task CompleteTask_OwnTask_MarksItDone()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Pay rent");

        var result = await RunAsync(userId, t => t.CompleteTaskAsync(task.Id.ToString()));

        Assert.Equal(new OkResult(true), result);
        Assert.True((await _database.FindTaskAsync(task.Id, Ct))!.IsCompleted);
    }

    [Fact]
    public async Task CompleteTask_AnotherUsersTask_IsNotFoundAndStaysOpen()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherUserId, Ct);
        var task = await _database.AddTaskAsync(otherUserId, otherInbox.Id, Ct, title: "Secret");

        var result = await RunAsync(userId, t => t.CompleteTaskAsync(task.Id.ToString()));

        Assert.Equal(new ToolError("Task not found."), result);
        Assert.False((await _database.FindTaskAsync(task.Id, Ct))!.IsCompleted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Pay rent")]
    public async Task CompleteTask_BadId_ReturnsAShortError(string? taskId)
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CompleteTaskAsync(taskId));

        Assert.Equal(new ToolError("taskId is missing or not an id."), result);
    }

    [Fact]
    public async Task CompleteTask_OwnTask_TellsTheScreenToReload()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Pay rent");

        var events = new List<AssistantEvent>();
        await RunAsync(userId, t => t.CompleteTaskAsync(task.Id.ToString()), events);

        Assert.IsType<DataChangedEvent>(events.Last());
    }

    [Fact]
    public async Task CreateTask_OnlyATitle_GoesToTheInbox()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var events = new List<AssistantEvent>();
        var result = Assert.IsType<CreatedTaskResult>(
            await RunAsync(userId, t => t.CreateTaskAsync("Pay rent"), events));

        Assert.Equal("Pay rent", result.Title);
        Assert.Equal("Inbox", result.List);
        var task = await _database.FindTaskAsync(result.Id, Ct);
        Assert.Equal(inbox.Id, task!.ListId);
        Assert.Equal(TaskPriority.Medium, task.Priority);
        Assert.Null(task.DueDate);
        Assert.IsType<DataChangedEvent>(events.Last());
    }

    [Fact]
    public async Task CreateTask_AllValues_StoresThem()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);

        var result = Assert.IsType<CreatedTaskResult>(await RunAsync(
            userId, t => t.CreateTaskAsync("Buy milk", list.Id.ToString(), "2026-12-04", "High", "Oat milk")));

        Assert.Equal(new CreatedTaskResult(result.Id, "Buy milk", new DateOnly(2026, 12, 4), "Groceries"), result);
        var task = await _database.FindTaskAsync(result.Id, Ct);
        Assert.Equal(list.Id, task!.ListId);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Equal("Oat milk", task.Notes);
    }

    [Fact]
    public async Task CreateTask_AnotherUsersList_IsNotFoundAndCreatesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherUserId, "Secret", Ct);

        var result = await RunAsync(userId, t => t.CreateTaskAsync("Sneaky", otherList.Id.ToString()));

        Assert.Equal(new ToolError("List not found."), result);
        await using var context = _database.CreateContext();
        Assert.Empty(context.Tasks);
    }

    [Theory]
    [InlineData(null, null, null, null, "title is missing.")]
    [InlineData("  ", null, null, null, "title is missing.")]
    [InlineData("Pay rent", "Groceries", null, null, "listId is not an id.")]
    [InlineData("Pay rent", null, "tomorrow", null, "dueDate must be YYYY-MM-DD.")]
    [InlineData("Pay rent", null, null, "urgent", "priority must be low, medium or high.")]
    public async Task CreateTask_BadValue_ReturnsAShortError(
        string? title, string? listId, string? dueDate, string? priority, string expected)
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateTaskAsync(title, listId, dueDate, priority));

        Assert.Equal(new ToolError(expected), result);
    }

    [Fact]
    public async Task CreateTask_DateOutOfRange_ReturnsTheDomainMessage()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateTaskAsync("Pay rent", dueDate: "1999-12-31"));

        Assert.IsType<ToolError>(result);
    }

    [Fact]
    public async Task UpdateTask_OnlyATitle_KeepsEverythingElse()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);
        var task = await _database.AddTaskAsync(
            userId, list.Id, Ct, title: "Buy milk", notes: "Oat milk", dueDate: Today, priority: TaskPriority.High);

        var events = new List<AssistantEvent>();
        var result = await RunAsync(userId, t => t.UpdateTaskAsync(task.Id.ToString(), title: "Buy bread"), events);

        Assert.Equal(new OkResult(true), result);
        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal("Buy bread", stored!.Title);
        Assert.Equal("Oat milk", stored.Notes);
        Assert.Equal(Today, stored.DueDate);
        Assert.Equal(TaskPriority.High, stored.Priority);
        Assert.Equal(list.Id, stored.ListId);
        Assert.IsType<DataChangedEvent>(events.Last());
    }

    [Fact]
    public async Task UpdateTask_AllValues_ChangesThemButKeepsTheNotes()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Buy milk", notes: "Oat milk");

        await RunAsync(userId, t => t.UpdateTaskAsync(
            task.Id.ToString(), "Buy bread", "2026-12-04", priority: "low", listId: list.Id.ToString()));

        var stored = await _database.FindTaskAsync(task.Id, Ct);
        Assert.Equal("Buy bread", stored!.Title);
        Assert.Equal(new DateOnly(2026, 12, 4), stored.DueDate);
        Assert.Equal(TaskPriority.Low, stored.Priority);
        Assert.Equal(list.Id, stored.ListId);
        Assert.Equal("Oat milk", stored.Notes);
    }

    [Fact]
    public async Task UpdateTask_ClearDueDate_RemovesIt()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct, dueDate: Today);

        await RunAsync(userId, t => t.UpdateTaskAsync(task.Id.ToString(), clearDueDate: true));

        Assert.Null((await _database.FindTaskAsync(task.Id, Ct))!.DueDate);
    }

    [Fact]
    public async Task UpdateTask_AnotherUsersTask_IsNotFoundAndUnchanged()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherUserId, Ct);
        var task = await _database.AddTaskAsync(otherUserId, otherInbox.Id, Ct, title: "Secret");

        var result = await RunAsync(userId, t => t.UpdateTaskAsync(task.Id.ToString(), title: "Hacked"));

        Assert.Equal(new ToolError("Task not found."), result);
        Assert.Equal("Secret", (await _database.FindTaskAsync(task.Id, Ct))!.Title);
    }

    [Fact]
    public async Task UpdateTask_MoveToAnotherUsersList_IsNotFoundAndStays()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var task = await _database.AddTaskAsync(userId, inbox.Id, Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherUserId, "Secret", Ct);

        var result = await RunAsync(userId, t => t.UpdateTaskAsync(task.Id.ToString(), listId: otherList.Id.ToString()));

        Assert.Equal(new ToolError("List not found."), result);
        Assert.Equal(inbox.Id, (await _database.FindTaskAsync(task.Id, Ct))!.ListId);
    }

    [Theory]
    [InlineData(null, null, null, null, null, "taskId is missing or not an id.")]
    [InlineData("Buy milk", null, null, null, null, "taskId is missing or not an id.")]
    [InlineData(AnyId, "tomorrow", null, null, null, "dueDate must be YYYY-MM-DD.")]
    [InlineData(AnyId, "2026-12-04", true, null, null, "Give dueDate or clearDueDate, not both.")]
    [InlineData(AnyId, null, null, "urgent", null, "priority must be low, medium or high.")]
    [InlineData(AnyId, null, null, null, "Groceries", "listId is not an id.")]
    public async Task UpdateTask_BadValue_ReturnsAShortError(
        string? taskId, string? dueDate, bool? clearDueDate, string? priority, string? listId, string expected)
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.UpdateTaskAsync(
            taskId, dueDate: dueDate, clearDueDate: clearDueDate, priority: priority, listId: listId));

        Assert.Equal(new ToolError(expected), result);
    }

    [Fact]
    public async Task DeleteTask_OwnTask_ShowsTheCardButDeletesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);
        var task = await _database.AddTaskAsync(userId, list.Id, Ct, title: "Buy milk", dueDate: Today);

        var events = new List<AssistantEvent>();
        var result = await RunAsync(userId, t => t.DeleteTaskAsync(task.Id.ToString(), Ct), events);

        Assert.Equal(new DeleteResult(ConfirmationShown: true, Deleted: false), result);
        Assert.NotNull(await _database.FindTaskAsync(task.Id, Ct));
        Assert.Equal(
            new ConfirmationRequiredEvent("deleteTask", task.Id, "Delete \"Buy milk\" (Groceries, due 2026-11-27)?"),
            Assert.Single(events.OfType<ConfirmationRequiredEvent>()));
        Assert.DoesNotContain(events, e => e is DataChangedEvent);
    }

    [Fact]
    public async Task DeleteTask_SecondInOneTurn_IsRefused()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);
        var first = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "First");
        var second = await _database.AddTaskAsync(userId, inbox.Id, Ct, title: "Second");

        var events = new List<AssistantEvent>();
        var result = await RunAsync(
            userId,
            async t =>
            {
                await t.DeleteTaskAsync(first.Id.ToString(), Ct);
                return await t.DeleteTaskAsync(second.Id.ToString(), Ct);
            },
            events);

        Assert.Equal(new ToolError("Only one deletion at a time."), result);
        Assert.Equal(first.Id, Assert.Single(events.OfType<ConfirmationRequiredEvent>()).TaskId);
    }

    [Fact]
    public async Task DeleteTask_AnotherUsersTask_IsNotFoundAndShowsNoCard()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherInbox = await _database.GetInboxAsync(otherUserId, Ct);
        var task = await _database.AddTaskAsync(otherUserId, otherInbox.Id, Ct, title: "Secret");

        var events = new List<AssistantEvent>();
        var result = await RunAsync(userId, t => t.DeleteTaskAsync(task.Id.ToString(), Ct), events);

        Assert.Equal(new ToolError("Task not found."), result);
        Assert.DoesNotContain(events, e => e is ConfirmationRequiredEvent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Buy milk")]
    public async Task DeleteTask_BadId_ReturnsAShortError(string? taskId)
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.DeleteTaskAsync(taskId, Ct));

        Assert.Equal(new ToolError("taskId is missing or not an id."), result);
    }

    [Fact]
    public async Task CreateAITools_Always_OffersTheSixToolsWithDescriptions()
    {
        var userId = await _database.AddUserAsync(Ct);

        IList<AITool> tools = [];
        await RunAsync(userId, t => Task.FromResult<object>(tools = t.CreateAITools()));

        Assert.Equal(
            ["get_lists", "get_tasks", "create_task", "update_task", "complete_task", "delete_task"],
            tools.Select(tool => tool.Name));
        Assert.All(tools, tool => Assert.False(string.IsNullOrWhiteSpace(tool.Description)));
    }

    [Fact]
    public async Task CreateAITools_Always_NoParameterIsRequiredOrACancellationToken()
    {
        var userId = await _database.AddUserAsync(Ct);

        IList<AITool> tools = [];
        await RunAsync(userId, t => Task.FromResult<object>(tools = t.CreateAITools()));

        Assert.All(tools.Cast<AIFunction>(), tool =>
        {
            Assert.False(tool.JsonSchema.TryGetProperty("required", out _), tool.Name);
            var parameters = tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(p => p.Name);
            Assert.DoesNotContain("ct", parameters);
        });
    }

    [Theory]
    [InlineData("get_lists", "succeeded")]
    [InlineData("get_tasks", "failed")]
    [InlineData("create_task", "failed")]
    [InlineData("update_task", "failed")]
    [InlineData("complete_task", "failed")]
    [InlineData("delete_task", "failed")]
    public async Task CreateAITools_CalledWithoutArguments_RunsItsOwnChecks(string name, string status)
    {
        var userId = await _database.AddUserAsync(Ct);

        var events = new List<AssistantEvent>();
        await RunAsync(
            userId,
            async t =>
            {
                var tool = t.CreateAITools().Cast<AIFunction>().Single(tool => tool.Name == name);
                return await tool.InvokeAsync(new AIFunctionArguments(), Ct) ?? "";
            },
            events);

        Assert.Equal([new ToolCalledEvent(name, status)], events);
    }

    private async Task<object> RunAsync(Guid userId, Func<TaskTools, Task<object>> call, List<AssistantEvent>? events = null)
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddApplication()
            .AddSingleton<TimeProvider>(_database.Time)
            .AddScoped<IAppDbContext>(_ => _database.CreateContext())
            .AddScoped<ICurrentUser>(_ => new FakeCurrentUser(userId))
            .BuildServiceProvider();
        await using var request = services.CreateAsyncScope();
        var turn = request.ServiceProvider.GetRequiredService<AssistantTurnContext>();
        turn.TimeZone = "Europe/Paris";

        var result = await call(request.ServiceProvider.GetRequiredService<TaskTools>());
        events?.AddRange(turn.Events);
        return result;
    }
}
