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
    public void Model_ResolvedTwice_IsOneSharedInstance()
    {
        using var provider = Build([]);

        Assert.Same(
            provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey),
            provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
    }

    [Fact]
    public void Model_WithoutTheKey_IsNotRegistered()
    {
        using var provider = Build([]);

        Assert.Null(provider.GetService<IChatClient>());
    }

    // The real registration (AddInfrastructure), with the given settings and environment.
    private static ServiceProvider Build(
        Dictionary<string, string?> settings, string environment = "Development")
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }
}
