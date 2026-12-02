using System.Text.Json;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantEventTests
{
    private static readonly Guid Id = new("01900000-0000-7000-8000-000000000000");

    public static TheoryData<AssistantEvent, string> Events => new()
    {
        { new TextDeltaEvent("Hi"), """{"type":"textDelta","text":"Hi"}""" },
        { new ToolCalledEvent("get_lists", "succeeded"), """{"type":"toolCalled","tool":"get_lists","status":"succeeded"}""" },
        { new DataChangedEvent(["tasks", "lists"]), """{"type":"dataChanged","resources":["tasks","lists"]}""" },
        { new ConfirmationRequiredEvent("deleteTask", Id, "Delete?"), """{"type":"confirmationRequired","action":"deleteTask","taskId":"01900000-0000-7000-8000-000000000000","summary":"Delete?"}""" },
        { new ErrorEvent("Oops", "Try again."), """{"type":"error","title":"Oops","detail":"Try again."}""" },
        { new DoneEvent(Id), """{"type":"done","turnId":"01900000-0000-7000-8000-000000000000"}""" },
    };

    [Theory]
    [MemberData(nameof(Events))]
    public void Serialize_Event_MatchesTheContract(AssistantEvent assistantEvent, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(assistantEvent, JsonSerializerOptions.Web));
    }
}
