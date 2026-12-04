using MyTodoApp.Domain.Assistant;
using MyTodoApp.Domain.Common;
using MyTodoApp.Domain.UnitTests.Common;

namespace MyTodoApp.Domain.UnitTests.Assistant;

public sealed class AssistantTurnTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly Guid ClientMessageId = Guid.CreateVersion7();
    private readonly FixedTimeProvider _time = new();

    [Fact]
    public void Start_ValidMessage_IsRunningWithNoAnswerYet()
    {
        var turn = AssistantTurn.Start(UserId, ClientMessageId, "  Add milk  ", _time.GetUtcNow());

        Assert.Equal(7, turn.Id.Version);
        Assert.Equal(UserId, turn.UserId);
        Assert.Equal(ClientMessageId, turn.ClientMessageId);
        Assert.Equal("Add milk", turn.UserText);
        Assert.Equal("", turn.AssistantText);
        Assert.Equal("", turn.ActionsDone);
        Assert.Null(turn.ConfirmTaskId);
        Assert.Equal(AssistantTurnStatus.Running, turn.Status);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, turn.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, turn.CreatedAt.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Start_BlankMessage_Throws(string message)
    {
        var exception = Assert.Throws<DomainValidationException>(
            () => AssistantTurn.Start(UserId, ClientMessageId, message, _time.GetUtcNow()));

        Assert.Equal("message", exception.Field);
    }

    [Fact]
    public void Start_MessageOf2000Characters_IsAcceptedButOneMoreIsNot()
    {
        AssistantTurn.Start(UserId, ClientMessageId, new string('a', 2000), _time.GetUtcNow());

        Assert.Throws<DomainValidationException>(
            () => AssistantTurn.Start(UserId, ClientMessageId, new string('a', 2001), _time.GetUtcNow()));
    }

    [Fact]
    public void Record_AnswerAndActions_StoresThem()
    {
        var turn = AssistantTurn.Start(UserId, ClientMessageId, "Add milk", _time.GetUtcNow());
        var taskId = Guid.CreateVersion7();

        turn.Record("Done.", ["create_task", "create_task"], taskId);

        Assert.Equal("Done.", turn.AssistantText);
        Assert.Equal("create_task,create_task", turn.ActionsDone);
        Assert.Equal(taskId, turn.ConfirmTaskId);
        Assert.Equal(AssistantTurnStatus.Running, turn.Status);
    }

    [Fact]
    public void Record_LongAnswer_IsCutTo4000WithAnEllipsis()
    {
        var turn = AssistantTurn.Start(UserId, ClientMessageId, "Tell me a story", _time.GetUtcNow());

        turn.Record(new string('a', 5000), [], null);

        Assert.Equal(4000, turn.AssistantText.Length);
        Assert.EndsWith("a…", turn.AssistantText);
    }

    [Fact]
    public void Record_CutWouldSplitAnEmoji_CutsBeforeIt()
    {
        var turn = AssistantTurn.Start(UserId, ClientMessageId, "Tell me a story", _time.GetUtcNow());
        var answer = new string('a', 3998) + "😀" + "more text";

        turn.Record(answer, [], null);

        Assert.Equal(new string('a', 3998) + "…", turn.AssistantText);
    }

    [Theory]
    [InlineData(AssistantTurnStatus.Completed)]
    [InlineData(AssistantTurnStatus.Failed)]
    [InlineData(AssistantTurnStatus.Interrupted)]
    public void Finish_EndStatus_SetsIt(AssistantTurnStatus status)
    {
        var turn = AssistantTurn.Start(UserId, ClientMessageId, "Add milk", _time.GetUtcNow());

        turn.Finish(status);

        Assert.Equal(status, turn.Status);
    }

    [Theory]
    [InlineData(AssistantTurnStatus.Running)]
    [InlineData((AssistantTurnStatus)99)]
    public void Finish_NotAnEndStatus_Throws(AssistantTurnStatus status)
    {
        var turn = AssistantTurn.Start(UserId, ClientMessageId, "Add milk", _time.GetUtcNow());

        Assert.Throws<ArgumentOutOfRangeException>(() => turn.Finish(status));
    }

    [Fact]
    public void AssistantTurnStatus_Values_MatchSpec()
    {
        Assert.Equal(1, (int)AssistantTurnStatus.Running);
        Assert.Equal(2, (int)AssistantTurnStatus.Completed);
        Assert.Equal(3, (int)AssistantTurnStatus.Failed);
        Assert.Equal(4, (int)AssistantTurnStatus.Interrupted);
    }
}
