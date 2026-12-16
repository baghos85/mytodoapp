using System.Text.Json.Serialization;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>One thing the chat screen is told while the assistant answers (SPEC 11.5).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextDeltaEvent), "textDelta")]
[JsonDerivedType(typeof(ToolCalledEvent), "toolCalled")]
[JsonDerivedType(typeof(DataChangedEvent), "dataChanged")]
[JsonDerivedType(typeof(ConfirmationRequiredEvent), "confirmationRequired")]
[JsonDerivedType(typeof(ErrorEvent), "error")]
[JsonDerivedType(typeof(DoneEvent), "done")]
public abstract record AssistantEvent;

/// <summary>A piece of the answer.</summary>
public sealed record TextDeltaEvent(string Text) : AssistantEvent;

/// <summary>
/// A tool ran; <paramref name="Status"/> is <c>succeeded</c> or <c>failed</c>. <paramref name="Count"/> only for a
/// tool that reports one (a succeeded <c>create_tasks</c>: the tasks created); left out of the JSON when null.
/// </summary>
public sealed record ToolCalledEvent(
    string Tool,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Count = null) : AssistantEvent;

/// <summary>A tool changed data, so the screen must load it again.</summary>
public sealed record DataChangedEvent(IReadOnlyList<string> Resources) : AssistantEvent;

/// <summary>The user must press Delete or Cancel.</summary>
public sealed record ConfirmationRequiredEvent(string Action, Guid TaskId, string Summary) : AssistantEvent;

/// <summary>The turn failed. Fixed texts, never an exception message.</summary>
public sealed record ErrorEvent(string Title, string Detail) : AssistantEvent;

/// <summary>The turn is finished and stored.</summary>
public sealed record DoneEvent(Guid TurnId) : AssistantEvent;
