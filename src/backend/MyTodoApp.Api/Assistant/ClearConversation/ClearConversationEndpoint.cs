using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Assistant.ClearConversation;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Assistant.ClearConversation;

/// <summary>
/// Endpoint 24, <c>DELETE /api/v1/assistant/conversation</c>: <c>204</c>, also when empty; <c>409</c> "The assistant
/// is still answering." while a turn is running (not one older than two minutes). Usage is not reset.
/// </summary>
public static class ClearConversationEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapDelete("/conversation", HandleAsync)
            .WithName("ClearAssistantConversation")
            .ProducesProblem(StatusCodes.Status409Conflict);

    internal static async Task<NoContent> HandleAsync(
        ICommandHandler<ClearConversationCommand> handler,
        CancellationToken ct)
    {
        await handler.HandleAsync(new ClearConversationCommand(), ct);
        return TypedResults.NoContent();
    }
}
