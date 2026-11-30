using MyTodoApp.Domain.TaskLists;
using MyTodoApp.Domain.Tasks;

namespace MyTodoApp.Application.TaskLists.GetTaskLists;

/// <summary>Hand-written mapping from <see cref="TaskList"/> to <see cref="TaskListDto"/> (no AutoMapper).</summary>
public static class TaskListMappings
{
    /// <summary>
    /// Projects lists straight to DTOs in SQL; <c>openTaskCount</c> and <c>completedTaskCount</c> are subqueries on
    /// <paramref name="tasks"/> (index <c>(ListId, IsCompleted)</c>). The caller filters <paramref name="lists"/> by the
    /// current user.
    /// </summary>
    public static IQueryable<TaskListDto> SelectDto(this IQueryable<TaskList> lists, IQueryable<TodoTask> tasks) =>
        lists.Select(list => new TaskListDto(
            list.Id,
            list.Name,
            list.IsDefault,
            tasks.Count(task => task.ListId == list.Id && !task.IsCompleted),
            tasks.Count(task => task.ListId == list.Id && task.IsCompleted),
            list.CreatedAt,
            list.UpdatedAt));

    /// <summary>Maps a list whose task counts are already known (e.g. <c>0</c> and <c>0</c> for a new list).</summary>
    public static TaskListDto ToDto(this TaskList list, int openTaskCount, int completedTaskCount) =>
        new(list.Id, list.Name, list.IsDefault, openTaskCount, completedTaskCount, list.CreatedAt, list.UpdatedAt);
}
