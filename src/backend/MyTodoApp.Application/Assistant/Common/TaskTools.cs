using System.ComponentModel;
using MyTodoApp.Application.Common;
using MyTodoApp.Application.TaskLists.Common;
using MyTodoApp.Application.TaskLists.GetTaskLists;

namespace MyTodoApp.Application.Assistant.Common;

/// <summary>The assistant's tools (SPEC 11.6): thin methods over the existing handlers, for the signed-in user.</summary>
public sealed class TaskTools(IQueryHandler<GetTaskListsQuery, TaskListCollectionDto> getTaskLists)
{
    [Description("Gets the user's lists.")]
    public async Task<ListsResult> GetListsAsync(CancellationToken ct)
    {
        var lists = await getTaskLists.HandleAsync(new GetTaskListsQuery(), ct);
        return new ListsResult(
            [.. lists.Items.Select(l => new ListItem(l.Id, l.Name, l.IsDefault, l.OpenTaskCount))]);
    }
}

/// <summary>Result of <c>get_lists</c>.</summary>
public sealed record ListsResult(IReadOnlyList<ListItem> Lists);

/// <summary>One list, with only what the model needs.</summary>
public sealed record ListItem(Guid Id, string Name, bool IsInbox, int OpenTaskCount);
