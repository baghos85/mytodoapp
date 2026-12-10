using Anthropic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantModelRegistrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Model_NothingConfigured_IsCreatedButCanNotBeCalled()
    {
        using var provider = Build([]);

        var model = provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey);

        Assert.IsType<NotConfiguredChatClient>(model);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => model.GetResponseAsync([new(ChatRole.User, "Hi")], cancellationToken: Ct));
        Assert.Throws<InvalidOperationException>(
            () => model.GetStreamingResponseAsync([new(ChatRole.User, "Hi")], cancellationToken: Ct));
    }

    [Fact]
    public void Model_FakeModelInDevelopment_IsTheScriptedOne()
    {
        using var provider = Build(new() { ["Assistant:UseFakeModel"] = "true" });

        Assert.IsType<ScriptedChatClient>(provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
    }

    [Fact]
    public void Model_FakeModelOutsideDevelopment_IsNeverCreated()
    {
        using var provider = Build(new() { ["Assistant:UseFakeModel"] = "true" }, Environments.Production);

        Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
    }

    [Fact]
    public void Model_ClaudeConfigured_IsClaudeOnTheResourceWithoutRetriesOrTelemetry()
    {
        using var provider = Build(new() { ["Assistant:ResourceName"] = "mytodoapp-ai", ["Assistant:Model"] = "claude" });

        var model = provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey);

        Assert.IsType<ClaudeChatClient>(model);
        var metadata = model.GetService<ChatClientMetadata>()!;
        Assert.Equal(new Uri("https://mytodoapp-ai.services.ai.azure.com/anthropic"), metadata.ProviderUri);
        Assert.Equal("claude", metadata.DefaultModelId);
        var anthropic = model.GetService<IAnthropicClient>()!;
        Assert.Equal(0, anthropic.MaxRetries);
        Assert.False(anthropic.OpenTelemetry?.Traces?.Enabled);
    }

    [Fact]
    public void Model_ClaudeConfiguredOutsideDevelopment_IsCreatedWithTheManagedIdentity()
    {
        using var provider = Build(
            new()
            {
                ["Assistant:ResourceName"] = "mytodoapp-ai",
                ["Assistant:Model"] = "claude",
                ["Assistant:ManagedIdentityClientId"] = "00000000-0000-0000-0000-000000000001",
            },
            Environments.Production);

        Assert.IsType<ClaudeChatClient>(provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
    }

    [Fact]
    public void Model_FakeModelAndClaudeConfigured_IsTheScriptedOne()
    {
        using var provider = Build(new()
        {
            ["Assistant:UseFakeModel"] = "true",
            ["Assistant:ResourceName"] = "mytodoapp-ai",
            ["Assistant:Model"] = "claude",
        });

        Assert.IsType<ScriptedChatClient>(provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
    }

    [Fact]
    public void Model_ResolvedTwice_IsOneSharedInstance()
    {
        using var provider = Build([]);

        Assert.Same(
            provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey),
            provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
    }

    [Fact]
    public void Pipeline_Resolved_IsFunctionInvocationOverTheBudgetOverTheModel()
    {
        using var provider = Build([]);

        var pipeline = provider.GetRequiredService<IChatClient>();

        // Each layer answers GetService for itself and asks the layer below for anything else.
        Assert.IsType<FunctionInvokingChatClient>(pipeline);
        var budget = Assert.IsType<BudgetChatClient>(pipeline.GetService(typeof(BudgetChatClient)));
        Assert.Null(budget.GetService(typeof(FunctionInvokingChatClient)));
        Assert.Same(
            provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey),
            budget.GetService(typeof(NotConfiguredChatClient)));
    }

    [Fact]
    public void Pipeline_ResolvedTwice_IsOneSharedInstance()
    {
        using var provider = Build([]);

        Assert.Same(provider.GetRequiredService<IChatClient>(), provider.GetRequiredService<IChatClient>());
    }

    // The real registration (AddInfrastructure), with the given settings and environment.
    private static ServiceProvider Build(
        Dictionary<string, string?> settings, string environment = "Development")
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }
}
