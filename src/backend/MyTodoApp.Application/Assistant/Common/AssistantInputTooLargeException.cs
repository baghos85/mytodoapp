namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// One model call would send more than the input cap (SPEC 11.9 step 1), so it is not made and nothing is reserved.
/// The engine turns it into the event "That is too much at once".
/// </summary>
public sealed class AssistantInputTooLargeException()
    : Exception("The request to the AI model is too large.");
