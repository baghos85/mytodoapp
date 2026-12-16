using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.UnitTests.Common;
using MyTodoApp.Application.UnitTests.TaskLists.Common;
using MyTodoApp.Application.UnitTests.Tasks.Common;
using MyTodoApp.Domain.TaskLists;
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
    public async Task CreateTasks_OnlyTitles_AddsThemToTheInboxInOrder()
    {
        var userId = await _database.AddUserAsync(Ct);
        var inbox = await _database.GetInboxAsync(userId, Ct);

        var (result, turn) = await RunInTurnAsync(userId, t => t.CreateTasksAsync([" Bread ", "Milk", "Eggs"]));

        var created = Assert.IsType<CreatedTasksResult>(result);
        Assert.Equal(["Bread", "Milk", "Eggs"], created.Tasks.Select(t => t.Title));
        Assert.All(created.Tasks, t => Assert.Equal("Inbox", t.List));
        Assert.All(created.Tasks, t => Assert.Null(t.DueDate));
        await using var context = _database.CreateContext();
        var stored = await context.Tasks.Where(t => t.UserId == userId).ToListAsync(Ct);
        Assert.Equal(3, stored.Count);
        Assert.All(stored, t => Assert.Equal((inbox.Id, TaskPriority.Medium), (t.ListId, t.Priority)));
        Assert.Collection(
            turn.Events,
            e => Assert.Equal(new ToolCalledEvent("create_tasks", "succeeded", 3), e),
            e => Assert.IsType<DataChangedEvent>(e));
        Assert.Equal(["create_tasks:3"], turn.ActionsDone);
    }

    [Fact]
    public async Task CreateTasks_AllValues_StoresThemForEveryTask()
    {
        var userId = await _database.AddUserAsync(Ct);
        var list = await _database.AddListAsync(userId, "Groceries", Ct);

        var result = Assert.IsType<CreatedTasksResult>(await RunAsync(
            userId, t => t.CreateTasksAsync(["Bread", "Milk"], list.Id.ToString(), "2026-12-04", "High")));

        Assert.Equal(
            [
                new CreatedTaskResult(result.Tasks[0].Id, "Bread", new DateOnly(2026, 12, 4), "Groceries"),
                new CreatedTaskResult(result.Tasks[1].Id, "Milk", new DateOnly(2026, 12, 4), "Groceries"),
            ],
            result.Tasks);
        foreach (var created in result.Tasks)
        {
            var task = await _database.FindTaskAsync(created.Id, Ct);
            Assert.Equal((list.Id, TaskPriority.High, (string?)null), (task!.ListId, task.Priority, task.Notes));
        }
    }

    [Fact]
    public async Task CreateTasks_Twenty_AddsAllOfThemInOneCall()
    {
        var userId = await _database.AddUserAsync(Ct);
        var titles = Enumerable.Range(1, 20).Select(i => $"Food {i}").ToArray();

        var (result, turn) = await RunInTurnAsync(userId, t => t.CreateTasksAsync(titles));

        Assert.Equal(20, Assert.IsType<CreatedTasksResult>(result).Tasks.Count);
        Assert.Equal(1, turn.ToolCalls);
        Assert.Equal(["create_tasks:20"], turn.ActionsDone);
    }

    [Fact]
    public async Task CreateTasks_TwentyOneTitles_ReturnsAnErrorAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var titles = Enumerable.Range(1, 21).Select(i => $"Food {i}").ToArray();

        var (result, turn) = await RunInTurnAsync(userId, t => t.CreateTasksAsync(titles));

        Assert.Equal(new ToolError("Give 1 to 20 titles."), result);
        await AssertNoTasksAsync(userId);
        Assert.Equal([new ToolCalledEvent("create_tasks", "failed")], turn.Events);
        Assert.Empty(turn.ActionsDone);
    }

    [Fact]
    public async Task CreateTasks_OneBadTitle_ReturnsAnErrorAndSavesNone()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateTasksAsync(["Bread", "  ", "Eggs"]));

        Assert.Equal(new ToolError("Title 2: The title must be between 1 and 200 characters."), result);
        await AssertNoTasksAsync(userId);
    }

    [Fact]
    public async Task CreateTasks_AnotherUsersList_IsNotFoundAndCreatesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        var otherList = await _database.AddListAsync(otherUserId, "Secret", Ct);

        var result = await RunAsync(userId, t => t.CreateTasksAsync(["Sneaky", "Sneakier"], otherList.Id.ToString()));

        Assert.Equal(new ToolError("List not found."), result);
        await using var context = _database.CreateContext();
        Assert.Empty(context.Tasks);
    }

    public static TheoryData<string[]?, string?, string?, string?, string> CreateTasksBadValues => new()
    {
        { null, null, null, null, "titles is missing." },
        { [], null, null, null, "titles is missing." },
        { ["Bread", "Milk"], "Groceries", null, null, "listId is not an id." },
        { ["Bread", "Milk"], null, "tomorrow", null, "dueDate must be YYYY-MM-DD." },
        { ["Bread", "Milk"], null, null, "urgent", "priority must be low, medium or high." },
    };

    [Theory]
    [MemberData(nameof(CreateTasksBadValues))]
    public async Task CreateTasks_BadValue_ReturnsAShortErrorAndSavesNothing(
        string[]? titles, string? listId, string? dueDate, string? priority, string expected)
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateTasksAsync(titles, listId, dueDate, priority));

        Assert.Equal(new ToolError(expected), result);
        await AssertNoTasksAsync(userId);
    }

    [Fact]
    public async Task CreateTasks_DateOutOfRange_ReturnsTheDomainMessageAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateTasksAsync(["Bread", "Milk"], dueDate: "1999-12-31"));

        Assert.Equal(new ToolError("The due date must be between 2000-01-01 and 2099-12-31."), result);
        await AssertNoTasksAsync(userId);
    }

    [Fact]
    public async Task CreateTasks_AfterAFailedBatch_TheNextBatchWorks()
    {
        var userId = await _database.AddUserAsync(Ct);

        var (result, turn) = await RunInTurnAsync(userId, async t =>
        {
            await t.CreateTasksAsync(["Bread", ""]);
            return await t.CreateTasksAsync(["Bread", "Milk"]);
        });

        Assert.Equal(2, Assert.IsType<CreatedTasksResult>(result).Tasks.Count);
        Assert.Equal(2, turn.ToolCalls);
        Assert.Equal(["create_tasks:2"], turn.ActionsDone);
    }

    [Fact]
    public async Task CreateTasks_Result_SendsTheModelOnlyTheTasks()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateTasksAsync(["Bread", "Milk"]));

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
        Assert.Equal(["tasks"], json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["id", "title", "dueDate", "list"],
            json.RootElement.GetProperty("tasks")[0].EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task CreateTasks_TitlesAsAModelSendsThem_AreReadAndOnlyTheTasksGoBack()
    {
        var userId = await _database.AddUserAsync(Ct);
        using var arguments = JsonDocument.Parse("""{ "titles": ["Bread", "Milk"] }""");

        var result = await RunAsync(userId, async t =>
        {
            var tool = t.CreateAITools().Cast<AIFunction>().Single(tool => tool.Name == "create_tasks");
            var args = new AIFunctionArguments(
                arguments.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone()));
            return await tool.InvokeAsync(args, Ct) ?? "";
        });

        var json = Assert.IsType<JsonElement>(result);
        Assert.Equal(["tasks"], json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["Bread", "Milk"],
            json.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task CreateList_Name_CreatesItTrimmedAndReportsIt()
    {
        var userId = await _database.AddUserAsync(Ct);

        var (result, turn) = await RunInTurnAsync(userId, t => t.CreateListAsync("  Trip  "));

        var created = Assert.IsType<CreatedListResult>(result);
        Assert.Equal("Trip", created.Name);
        await using var context = _database.CreateContext();
        var list = await context.TaskLists.SingleAsync(l => l.Id == created.Id, Ct);
        Assert.Equal((userId, "Trip", false), (list.UserId, list.Name, list.IsDefault));
        Assert.Collection(
            turn.Events,
            e => Assert.Equal(new ToolCalledEvent("create_list", "succeeded"), e),
            e => Assert.IsType<DataChangedEvent>(e));
        Assert.Equal(["create_list"], turn.ActionsDone);
        Assert.Equal(1, turn.ToolCalls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateList_MissingOrBlankName_ReturnsAShortErrorAndSavesNothing(string? name)
    {
        var userId = await _database.AddUserAsync(Ct);

        var (result, turn) = await RunInTurnAsync(userId, t => t.CreateListAsync(name));

        Assert.Equal(new ToolError("name is missing."), result);
        await AssertOnlyTheInboxAsync(userId);
        Assert.Equal([new ToolCalledEvent("create_list", "failed")], turn.Events);
        Assert.Empty(turn.ActionsDone);
    }

    [Fact]
    public async Task CreateList_NameTooLong_ReturnsTheDomainMessageAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);

        var result = await RunAsync(userId, t => t.CreateListAsync(new string('x', TaskList.NameMaxLength + 1)));

        Assert.Equal(new ToolError("The name must be between 1 and 100 characters."), result);
        await AssertOnlyTheInboxAsync(userId);
    }

    [Fact]
    public async Task CreateList_NameAlreadyUsed_ReturnsAnErrorNotTheExistingList()
    {
        // SQLite compares case-sensitively; another casing is covered against SQL Server (CreateList endpoint tests).
        var userId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(userId, "Groceries", Ct);

        var (result, turn) = await RunInTurnAsync(userId, t => t.CreateListAsync(" Groceries "));

        Assert.Equal(new ToolError("A list with this name already exists."), result);
        await using var context = _database.CreateContext();
        Assert.Equal(2, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
        Assert.Equal([new ToolCalledEvent("create_list", "failed")], turn.Events);
        Assert.Empty(turn.ActionsDone);
    }

    [Fact]
    public async Task CreateList_AnotherUsersListName_IsFree()
    {
        var userId = await _database.AddUserAsync(Ct);
        var otherUserId = await _database.AddUserAsync(Ct);
        await _database.AddListAsync(otherUserId, "Groceries", Ct);

        var result = await RunAsync(userId, t => t.CreateListAsync("Groceries"));

        Assert.Equal("Groceries", Assert.IsType<CreatedListResult>(result).Name);
    }

    [Fact]
    public async Task CreateList_HundredListsAlready_ReturnsTheLimitAndSavesNothing()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddListsAsync(userId, TaskList.MaxListsPerUser - 1);

        var result = await RunAsync(userId, t => t.CreateListAsync("One more"));

        Assert.Equal(new ToolError("You can have at most 100 lists."), result);
        await using var context = _database.CreateContext();
        Assert.Equal(TaskList.MaxListsPerUser, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
    }

    [Fact]
    public async Task CreateList_The100thList_IsCreated()
    {
        var userId = await _database.AddUserAsync(Ct);
        await AddListsAsync(userId, TaskList.MaxListsPerUser - 2);

        var result = await RunAsync(userId, t => t.CreateListAsync("Last one"));

        Assert.IsType<CreatedListResult>(result);
        await using var context = _database.CreateContext();
        Assert.Equal(TaskList.MaxListsPerUser, await context.TaskLists.CountAsync(l => l.UserId == userId, Ct));
    }

    [Fact]
    public async Task CreateListThenCreateTasks_NewList_AddsTheTasksToItWithTwoCalls()
    {
        var userId = await _database.AddUserAsync(Ct);

        var (result, turn) = await RunInTurnAsync(userId, async t =>
        {
            var list = Assert.IsType<CreatedListResult>(await t.CreateListAsync("Trip"));
            return await t.CreateTasksAsync(["Passport", "Tickets"], list.Id.ToString());
        });

        Assert.All(Assert.IsType<CreatedTasksResult>(result).Tasks, task => Assert.Equal("Trip", task.List));
        Assert.Equal(2, turn.ToolCalls);
        Assert.Equal(["create_list", "create_tasks:2"], turn.ActionsDone);
    }

    [Fact]
    public async Task OtherTools_Succeed_ReportNoCount()
    {
        var userId = await _database.AddUserAsync(Ct);

        var (_, turn) = await RunInTurnAsync(userId, async t =>
        {
            await t.GetListsAsync(Ct);
            await t.CreateTaskAsync("Bread");
            return await t.CreateListAsync("Trip");
        });

        Assert.All(turn.Events.OfType<ToolCalledEvent>(), e => Assert.Null(e.Count));
        Assert.Equal(["create_task", "create_list"], turn.ActionsDone);
    }

    [Fact]
    public async Task CreateAITools_Always_OffersTheEightToolsWithDescriptions()
    {
        var userId = await _database.AddUserAsync(Ct);

        IList<AITool> tools = [];
        await RunAsync(userId, t => Task.FromResult<object>(tools = t.CreateAITools()));

        Assert.Equal(
            ["get_lists", "get_tasks", "create_task", "create_tasks", "update_task", "complete_task", "delete_task", "create_list"],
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
    [InlineData("create_tasks", "failed")]
    [InlineData("update_task", "failed")]
    [InlineData("complete_task", "failed")]
    [InlineData("delete_task", "failed")]
    [InlineData("create_list", "failed")]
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
        var (result, turn) = await RunInTurnAsync(userId, call);
        events?.AddRange(turn.Events);
        return result;
    }

    // One turn: every tool call in "call" shares its AssistantTurnContext (tool count, events, actions).
    private async Task<(object Result, AssistantTurnContext Turn)> RunInTurnAsync(Guid userId, Func<TaskTools, Task<object>> call)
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
        return (result, turn);
    }

    private async Task AssertNoTasksAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        Assert.False(await context.Tasks.AnyAsync(t => t.UserId == userId, Ct));
    }

    private async Task AssertOnlyTheInboxAsync(Guid userId)
    {
        await using var context = _database.CreateContext();
        Assert.Equal(["Inbox"], await context.TaskLists.Where(l => l.UserId == userId).Select(l => l.Name).ToListAsync(Ct));
    }

    private async Task AddListsAsync(Guid userId, int count)
    {
        await using var context = _database.CreateContext();
        for (var i = 1; i <= count; i++)
        {
            context.TaskLists.Add(TaskList.Create(userId, $"List {i:D3}", _database.Time.GetUtcNow()));
        }

        await context.SaveChangesAsync(Ct);
    }
}
