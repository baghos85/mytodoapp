using Microsoft.Extensions.AI;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantChatOptionsTests
{
    [Fact]
    public void GetUserId_AfterSetUserId_ReturnsIt()
    {
        var userId = Guid.CreateVersion7();
        var options = new ChatOptions();

        AssistantChatOptions.SetUserId(options, userId);

        Assert.Equal(userId, AssistantChatOptions.GetUserId(options));
    }

    [Fact]
    public void GetUserId_NotSet_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => AssistantChatOptions.GetUserId(new ChatOptions()));
        Assert.Throws<InvalidOperationException>(() => AssistantChatOptions.GetUserId(null));
    }

    [Fact]
    public void WithoutUserId_Options_CopiesEverythingElseAndLeavesTheOriginalAlone()
    {
        var options = new ChatOptions { MaxOutputTokens = 1_000 };
        AssistantChatOptions.SetUserId(options, Guid.CreateVersion7());

        var copy = AssistantChatOptions.WithoutUserId(options);

        Assert.Equal(1_000, copy.MaxOutputTokens);
        Assert.False(copy.AdditionalProperties?.ContainsKey(AssistantChatOptions.UserIdKey) ?? false);
        Assert.True(options.AdditionalProperties!.ContainsKey(AssistantChatOptions.UserIdKey));
    }
}
