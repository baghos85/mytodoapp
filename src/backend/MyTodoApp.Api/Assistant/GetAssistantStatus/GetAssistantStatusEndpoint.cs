using Microsoft.AspNetCore.Http.HttpResults;
using MyTodoApp.Application.Assistant.GetAssistantStatus;
using MyTodoApp.Application.Common;

namespace MyTodoApp.Api.Assistant.GetAssistantStatus;

/// <summary>
/// Endpoint 25, <c>GET /api/v1/assistant/status</c>: <c>200 { available, usedPercent, limitReached, resetsAt }</c>.
/// Without access: <c>{ available: false, usedPercent: 0, limitReached: null, resetsAt: null }</c>; the UI then hides
/// the assistant (SPEC 11.4, "403 or hiding?").
/// </summary>
public static class GetAssistantStatusEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/status", HandleAsync)
            .WithName("GetAssistantStatus");

    internal static async Task<Ok<AssistantStatusDto>> HandleAsync(
        IQueryHandler<GetAssistantStatusQuery, AssistantStatusDto> handler,
        CancellationToken ct) =>
        TypedResults.Ok(await handler.HandleAsync(new GetAssistantStatusQuery(), ct));
}
