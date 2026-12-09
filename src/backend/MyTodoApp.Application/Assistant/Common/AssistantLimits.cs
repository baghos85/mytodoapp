namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The monthly limits that apply to one user, in nano-dollars (SPEC 11.9).</summary>
public sealed record AssistantLimits(long UserNanoUsd, long AppNanoUsd);
