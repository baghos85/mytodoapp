
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>Runs every tool the same way (SPEC 11.6): count it, give it a fresh scope, answer expected errors.</summary>
public sealed partial class ToolRunner(IServiceScopeFactory scopeFactory, AssistantTurnContext turn, ILogger<ToolRunner> logger)
{
    public const int MaxCallsPerTurn = 5;

    public async Task<object> RunAsync(
            string toolName, Func<IServiceProvider, Task<object>> tool, bool changesData = false)
    {
        ArgumentNullException.ThrowIfNull(tool);

        turn.ToolCalls++;
        if (turn.ToolCalls > MaxCallsPerTurn)
        {
            return new ToolError("Tool limit reached. Answer now.");
        }

        var started = Stopwatch.GetTimestamp();
        var status = "failed";
        int? count = null;
        await using var scope = scopeFactory.CreateAsyncScope();
        try
        {
            var result = await tool(scope.ServiceProvider);
            if (result is not ToolError)
            {
                status = "succeeded";
                count = (result as ICountedToolResult)?.Count;
            }

            return result;
        }
        catch (DomainException exception) when (exception is not AccountNotFoundException)
        {
            return new ToolError(exception.Message);
        }
        finally
        {
            LogToolCall(toolName, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            turn.Events.Enqueue(new ToolCalledEvent(toolName, status, count));

            // A write that succeeded: remember it (with its count, e.g. create_tasks:10), and tell the screen to load
            // the data again (SPEC 11.3, 11.5).
            if (changesData && status == "succeeded")
            {
                turn.ActionsDone.Add(count is { } n ? $"{toolName}:{n}" : toolName);
                turn.Events.Enqueue(new DataChangedEvent(["tasks", "lists"]));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Assistant tool {Tool} {Status} in {DurationMs} ms")]
    private partial void LogToolCall(string tool, string status, double durationMs);
}

/// <summary>A short error result the model can explain to the user.</summary>
public sealed record ToolError(string Error);

/// <summary>
/// A tool result with a count for the screen and <c>ActionsDone</c> (SPEC 11.5, 11.14). Implement it explicitly, so
/// the count is not a property of the result the model sees.
/// </summary>
public interface ICountedToolResult
{
    int Count { get; }
}
