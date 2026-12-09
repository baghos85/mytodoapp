using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The budget's own contexts: a new one for every operation, independent of the request's context, so a reservation
/// is never part of anything else the request saves (SPEC 11.9).
/// </summary>
internal interface IBudgetDbContextFactory
{
    /// <summary>For reserving: with the usual SQL retry. A repeated reserve can only count too much.</summary>
    AppDbContext CreateForReserve();

    /// <summary>
    /// For settling and refunding: without retry. If the connection drops after the commit, a retry would give the
    /// money back twice.
    /// </summary>
    AppDbContext CreateForSettle();
}
