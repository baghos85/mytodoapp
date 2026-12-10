using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class AssistantAccessTests
{
    private static readonly Guid Owner = Guid.CreateVersion7();

    [Fact]
    public void IsAllowed_NothingConfigured_NobodyIsAllowed()
    {
        using var provider = Build([]);

        Assert.False(provider.GetRequiredService<IAssistantAccess>().IsAllowed(Owner));
    }

    [Fact]
    public void IsAllowed_UserInAllowedUsersButClaudeNotConfigured_IsNotAllowed()
    {
        using var provider = Build(new() { ["Assistant:AllowedUsers:0"] = Owner.ToString() });

        Assert.False(provider.GetRequiredService<IAssistantAccess>().IsAllowed(Owner));
    }

    [Fact]
    public void IsAllowed_UserInAllowedUsersAndClaudeConfigured_OnlyThatUserIsAllowed()
    {
        using var provider = Build(new()
        {
            ["Assistant:AllowedUsers:0"] = Owner.ToString(),
            ["Assistant:ResourceName"] = "mytodoapp-ai",
            ["Assistant:Model"] = "claude",
        });
        var access = provider.GetRequiredService<IAssistantAccess>();

        Assert.True(access.IsAllowed(Owner));
        Assert.False(access.IsAllowed(Guid.CreateVersion7()));
    }

    [Fact]
    public void IsAllowed_FakeModelInDevelopment_EveryoneIsAllowed()
    {
        using var provider = Build(new() { ["Assistant:UseFakeModel"] = "true" });

        Assert.True(provider.GetRequiredService<IAssistantAccess>().IsAllowed(Guid.CreateVersion7()));
    }

    [Fact]
    public void LimitsFor_NothingConfigured_IsTwoAndTenDollars()
    {
        using var provider = Build([]);

        var limits = provider.GetRequiredService<IAssistantAccess>().LimitsFor(Owner);

        Assert.Equal(new AssistantLimits(2_000_000_000, 10_000_000_000), limits);
    }

    [Fact]
    public void LimitsFor_ConfiguredLimits_AreInNanoDollars()
    {
        using var provider = Build(new()
        {
            ["Assistant:UserMonthlyLimitUsd"] = "0.10",
            ["Assistant:AppMonthlyLimitUsd"] = "3",
        });

        var limits = provider.GetRequiredService<IAssistantAccess>().LimitsFor(Owner);

        Assert.Equal(new AssistantLimits(100_000_000, 3_000_000_000), limits);
    }

    [Fact]
    public void Options_FakeModelOutsideDevelopment_FailValidation()
    {
        using var provider = Build(new() { ["Assistant:UseFakeModel"] = "true" }, Environments.Production);

        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<AssistantOptions>>().Value);

        Assert.Contains("Assistant:UseFakeModel is only allowed in Development.", exception.Failures);
    }

    [Theory]
    [InlineData("Assistant:UserMonthlyLimitUsd", "-1")]
    [InlineData("Assistant:UserMonthlyLimitUsd", "-0.5")]
    [InlineData("Assistant:AppMonthlyLimitUsd", "1000.4")]
    [InlineData("Assistant:InputUsdPerMillionTokens", "0")]
    [InlineData("Assistant:TurnTimeoutSeconds", "121")]
    public void Options_ValueOutOfRange_FailValidation(string key, string value)
    {
        using var provider = Build(new() { [key] = value });

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<AssistantOptions>>().Value);
    }

    [Fact]
    public void ClaudeOptions_ResourceWithoutModel_FailValidation()
    {
        using var provider = Build(new() { ["Assistant:ResourceName"] = "mytodoapp-ai" });

        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<ClaudeOptions>>().Value);

        Assert.Contains("Assistant:Model is required when Assistant:ResourceName is set.", exception.Failures);
    }
    
    [Fact]
    public void ClaudeOptions_ResourceOutsideDevelopmentWithoutIdentity_FailValidation()
    {
        using var provider = Build(
            new() { ["Assistant:ResourceName"] = "mytodoapp-ai", ["Assistant:Model"] = "claude" },
            Environments.Production);

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ClaudeOptions>>().Value);
    }

    [Fact]
    public void ClaudeOptions_ResourceInDevelopmentWithoutIdentity_IsValid()
    {
        using var provider = Build(new() { ["Assistant:ResourceName"] = "mytodoapp-ai", ["Assistant:Model"] = "claude" });

        Assert.True(provider.GetRequiredService<IOptions<ClaudeOptions>>().Value.IsConfigured);
    }

    // The real registration (AddInfrastructure), with the given settings and environment.
    private static ServiceProvider Build(Dictionary<string, string?> settings, string environment = "Development")
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }
}
