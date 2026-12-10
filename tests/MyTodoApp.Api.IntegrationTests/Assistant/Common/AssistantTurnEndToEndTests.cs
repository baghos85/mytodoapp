using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Assistant.Common;

/// <summary>
/// One whole turn through the real registrations on SQL Server, with the scripted model (SPEC 11.16): engine →
/// function invocation → budget → model, the tools writing real tasks, and the budget charging real usage rows.
/// </summary>
public sealed class AssistantTurnEndToEndTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Today = new(2030, 5, 15);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Turn_AddATaskForToday_CreatesItReportsItAndChargesBothModelCalls()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);

        var events = await RunTurnAsync(host, "add Buy milk today");

        Assert.Equal(new ToolCalledEvent("create_task", "succeeded"), events[0]);
        Assert.IsType<DataChangedEvent>(events[1]);
        Assert.Equal("Done.", string.Concat(events.Skip(2).Cast<TextDeltaEvent>().Select(e => e.Text)));

        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var task = await context.Tasks.SingleAsync(t => t.UserId == userId, Ct);
        Assert.Equal("Buy milk", task.Title);
        Assert.Equal(Today, task.DueDate);

        // Two model calls (the tool request, then "Done."), each settled to 10 × 100 + 5 × 500 nano-dollars.
        Assert.Equal(7_000, await UserUsageAsync(userId));
    }

    [Fact]
    public async Task Turn_ProviderBusy_EndsWithTheBusyErrorAndRefunds()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId);

        var events = await RunTurnAsync(host, "[busy]");

        Assert.Equal([new ErrorEvent("The assistant is busy", "Please try again in a minute.")], events);
        Assert.Equal(0, await UserUsageAsync(userId));
    }

    [Fact]
    public async Task Turn_AllowanceTooSmallForTheWorstCase_EndsWithTheLimitAndCallsNothing()
    {
        var userId = await AddUserAsync();
        await using var host = CreateHost(userId, userLimitUsd: "0.000001");

        var events = await RunTurnAsync(host, "add Buy milk today");

        var error = Assert.IsType<ErrorEvent>(Assert.Single(events));
        Assert.Equal("Monthly limit reached", error.Title);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await context.Tasks.AnyAsync(t => t.UserId == userId, Ct));
        Assert.Equal(0, await UserUsageAsync(userId));
    }

    // The app on the same database, with the scripted model, and the given user signed in.
    private WebApplicationFactory<Program> CreateHost(Guid userId, string userLimitUsd = "2")
    {
        factory.Time.UtcNow = new DateTimeOffset(Today, new TimeOnly(10, 0), TimeSpan.Zero);
        return factory.WithWebHostBuilder(builder => builder
            .UseSetting("Assistant:UseFakeModel", "true")
            .UseSetting("Assistant:UserMonthlyLimitUsd", userLimitUsd)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser>(_ => new SignedIn(userId));
            }));
    }

    private static async Task<List<AssistantEvent>> RunTurnAsync(WebApplicationFactory<Program> host, string message)
    {
        await using var request = host.Services.CreateAsyncScope();
        request.ServiceProvider.GetRequiredService<AssistantTurnContext>().TimeZone = "UTC";
        var engine = request.ServiceProvider.GetRequiredService<IAssistantEngine>();

        var events = new List<AssistantEvent>();
        await foreach (var assistantEvent in engine.RunAsync([], message, Ct))
        {
            events.Add(assistantEvent);
        }

        return events;
    }

    private async Task<Guid> AddUserAsync()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var user = new User
        {
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        };
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Users.Add(user);
        await context.SaveChangesAsync(Ct);
        return user.Id;
    }

    private async Task<long> UserUsageAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.AssistantUsage
            .Where(u => u.UserId == userId)
            .Select(u => u.CostNanoUsd)
            .SingleOrDefaultAsync(Ct);
    }

    private sealed record SignedIn(Guid UserId) : ICurrentUser;
}
