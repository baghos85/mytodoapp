using Microsoft.EntityFrameworkCore;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Application.Tasks.Common;

/// <summary>
/// The list new tasks go to: what the create handlers need of it. <see cref="UserId"/> is the list's owner, which a
/// new task must carry (ADR-015).
/// </summary>
public sealed record TargetList(Guid Id, Guid UserId, string Name)
{
    /// <summary>
    /// Reads one of <paramref name="userId"/>'s lists without tracking it: <paramref name="listId"/>, or the user's
    /// Inbox when it is <c>null</c>.
    /// </summary>
    /// <exception cref="TaskListNotFoundException">No such list, or it belongs to another user.</exception>
    public static async Task<TargetList> FindAsync(
        IQueryable<TaskList> lists, Guid userId, Guid? listId, CancellationToken ct)
    {
        var owned = lists.AsNoTracking().Where(l => l.UserId == userId);
        owned = listId is { } id
            ? owned.Where(l => l.Id == id)
            : owned.Where(l => l.IsDefault);

        return await owned
            .Select(l => new TargetList(l.Id, l.UserId, l.Name))
            .SingleOrDefaultAsync(ct)
            ?? throw new TaskListNotFoundException();
    }
}
