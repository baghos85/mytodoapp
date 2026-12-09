namespace MyTodoApp.Application.Assistant.Common;

/// <summary>
/// The monthly budgets, in nano-dollars (SPEC 11.9). Before every model call the worst case is reserved; afterwards it
/// is settled to the real cost, or refunded when the provider was busy before any output. The limits come from
/// <see cref="IAssistantAccess"/>.
/// </summary>
public interface IAssistantBudget
{
    /// <summary>
    /// Adds <paramref name="worstNanoUsd"/> to the user's and the app's usage of the current UTC month, if both stay
    /// within their limits.
    /// </summary>
    /// <exception cref="Domain.Assistant.AssistantLimitReachedException">
    /// A limit would be exceeded; nothing is reserved.
    /// </exception>
    /// <exception cref="Domain.Common.AccountNotFoundException">
    /// The account was deleted meanwhile (its month row can't be created).
    /// </exception>
    Task<AssistantReservation> ReserveAsync(Guid userId, long worstNanoUsd, CancellationToken ct);

    /// <summary>
    /// Corrects <paramref name="reservation"/> to the real cost, in the month it was reserved. Tried once: a failure is
    /// logged and the reservation stays.
    /// </summary>
    Task SettleAsync(AssistantReservation reservation, long actualNanoUsd, CancellationToken ct);

    /// <summary>Gives the whole reservation back (busy before any output): settling with a cost of 0.</summary>
    Task RefundAsync(AssistantReservation reservation, CancellationToken ct);
}
