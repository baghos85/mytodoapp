using MyTodoApp.Application.Tasks.GetTask;

namespace MyTodoApp.Application.Tasks.GetListTasks;

/// <summary>
/// A task collection (SPEC 4.2 <c>TaskCollectionDto</c>): <c>{ "items": [...], "truncated": bool }</c>. At most
/// <see cref="MaxItems"/> items in the view's sort order; <see cref="Truncated"/> means more exist (SPEC 4.1).
/// </summary>
public sealed record TaskCollectionDto(IReadOnlyList<TaskDto> Items, bool Truncated)
{
    public const int MaxItems = 500;

    /// <summary>Rows to fetch so truncation can be detected: <c>Take(FetchCount)</c>, then <see cref="FromFetched"/>.</summary>
    public const int FetchCount = MaxItems + 1;

    /// <summary>
    /// Builds the collection from up to <see cref="FetchCount"/> sorted items: keeps the first <see cref="MaxItems"/>
    /// and sets <see cref="Truncated"/> if there were more.
    /// </summary>
    public static TaskCollectionDto FromFetched(IReadOnlyList<TaskDto> fetched) =>
        fetched.Count > MaxItems
            ? new TaskCollectionDto(fetched.Take(MaxItems).ToList(), Truncated: true)
            : new TaskCollectionDto(fetched, Truncated: false);
}
