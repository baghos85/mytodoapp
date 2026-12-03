using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The assistant's chat pipeline (SPEC 11.2, 11.6): the library's tool loop on top of the model, with safe settings.
/// </summary>
public static class AssistantChatPipeline
{
    /// <summary>Rounds of "model, then tools" per turn: a second stop after our 5 tool calls (SPEC 11.6).</summary>
    public const int MaxRounds = 6;

    public static IChatClient Create(IChatClient model) =>
        model.AsBuilder()
            .UseFunctionInvocation(NullLoggerFactory.Instance, functions =>
            {
                // A tool that throws ends the turn at once: the model can't retry a write with an unknown outcome.
                functions.MaximumConsecutiveErrorsPerRequest = 0;
                functions.MaximumIterationsPerRequest = MaxRounds;
                functions.AllowConcurrentInvocation = false;
                functions.IncludeDetailedErrors = false;
            })
            .Build();
}
