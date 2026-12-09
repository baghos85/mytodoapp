namespace MyTodoApp.Application.Assistant.Common;

/// <summary>What one model call reserved: whose budget, which UTC month, how many nano-dollars (SPEC 11.9).</summary>
public sealed record AssistantReservation(Guid UserId, DateOnly Month, long NanoUsd);
