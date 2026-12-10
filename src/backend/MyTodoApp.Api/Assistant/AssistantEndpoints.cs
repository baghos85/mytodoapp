using MyTodoApp.Api.Assistant.ClearConversation;
using MyTodoApp.Api.Assistant.GetAssistantStatus;
using MyTodoApp.Api.Assistant.GetConversation;

namespace MyTodoApp.Api.Assistant;

public static class AssistantEndpoints
{
    public const string Prefix = "/api/v1/assistant";

    /// <summary>
    /// The <c>/api/v1/assistant</c> group (SPEC 11.4; like <c>auth</c>, not a plural noun). Every endpoint requires a
    /// signed-in user and only sees that user's turns. Access (<c>IAssistantAccess</c>) is checked only where the
    /// assistant runs: 23 and 24 need sign-in only, so someone who lost access can still read and erase their chat.
    /// </summary>
    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix)
            .WithTags("Assistant")
            .RequireAuthorization();

        // Endpoint 22, POST /messages (the event stream, SPEC 11.4 and 11.5), is mapped here by issue 7a.
        GetConversationEndpoint.Map(group);
        ClearConversationEndpoint.Map(group);
        GetAssistantStatusEndpoint.Map(group);

        return endpoints;
    }
}
