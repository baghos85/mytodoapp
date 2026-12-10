using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Assistant.GetConversation;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Assistant.GetConversation;

/// <summary>
/// Endpoint 23, <c>GET /api/v1/assistant/conversation</c>: <c>200 { turns }</c>, the signed-in user's stored turns,
/// oldest first, at most 25; <c>{ "turns": [] }</c> when there are none.
/// </summary>
public static class GetConversationEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/conversation", HandleAsync)
            .WithName("GetAssistantConversation");

    internal static async Task<Ok<ConversationDto>> HandleAsync(
        IQueryHandler<GetConversationQuery, ConversationDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetConversationQuery(), ct));
}
