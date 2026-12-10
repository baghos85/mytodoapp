namespace MyTodoApp.Application.Assistant.SendMessage;

/// <summary>
/// One message to the assistant (SPEC 11.4, endpoint 22). <paramref name="ClientMessageId"/> is made by the client
/// once per message, so a resend is recognised; <paramref name="TimeZone"/> is an IANA id and decides "today".
/// </summary>
public sealed record SendMessageCommand(Guid ClientMessageId, string Message, string TimeZone);
