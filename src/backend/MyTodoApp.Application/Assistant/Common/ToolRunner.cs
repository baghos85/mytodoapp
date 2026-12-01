using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Domain.Common;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>Runs every tool the same way (SPEC 11.6): count it, give it a fresh scope, answer expected errors.</summary>
public sealed class ToolRunner(IServiceScopeFactory scopeFactory, AssistantTurnContext turn)
{
    public const int MaxCallsPerTurn = 5;

    public async Task<object> RunAsync(Func<IServiceProvider, Task<object>> tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        turn.ToolCalls++;
        if (turn.ToolCalls > MaxCallsPerTurn)
        {
            return new ToolError("Tool limit reached. Answer now.");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        try
        {
            return await tool(scope.ServiceProvider);
        }
        catch (DomainException exception) when (exception is not AccountNotFoundException)
        {
            return new ToolError(exception.Message);
        }
    }
}

/// <summary>A short error result the model can explain to the user.</summary>
public sealed record ToolError(string Error);
