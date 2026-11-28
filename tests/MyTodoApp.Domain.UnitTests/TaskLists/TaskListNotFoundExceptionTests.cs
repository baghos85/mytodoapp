using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.TaskLists;

namespace MyTodoApp.Domain.UnitTests.TaskLists;

public sealed class TaskListNotFoundExceptionTests
{
    [Fact]
    public void TaskListNotFoundException_Created_IsNotFoundWithGenericMessage()
    {
        var exception = new TaskListNotFoundException();

        Assert.IsAssignableFrom<NotFoundException>(exception);
        Assert.Equal("The list was not found.", exception.Message);
    }
}
