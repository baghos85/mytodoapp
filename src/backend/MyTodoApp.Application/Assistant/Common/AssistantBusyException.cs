namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// The AI provider was busy (HTTP 429, 503 or 529) before any output of that model call (SPEC 11.2). The budget
/// client refunds the call's reservation and rethrows; the engine turns it into the event "The assistant is busy".
/// Not a domain exception: it never becomes an HTTP status by itself.
/// </summary>
public sealed class AssistantBusyException(Exception? innerException = null)
    : Exception("The AI provider is busy.", innerException);
