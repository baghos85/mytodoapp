using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Common;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// The real model, created by the app's own registration (<c>AddInfrastructure</c>, keyed
/// <see cref="AssistantModel.ServiceKey"/>), so the evals call Claude exactly like the API does. The environment is
/// Development, so the registration signs in with the Azure CLI (<c>az login</c>, ADR-033): no key. Only the model is
/// resolved; nothing here opens the database.
/// </summary>
internal sealed class ClaudeModel : IDisposable
{
    private readonly ServiceProvider _services;

    private ClaudeModel(ServiceProvider services, IChatClient client)
    {
        _services = services;
        Client = client;
    }

    public IChatClient Client { get; }

    /// <param name="configuration">With <c>Assistant:ResourceName</c>; <c>Assistant:Model</c> is set to <paramref name="deployment"/>.</param>
    public static ClaudeModel Create(IConfiguration configuration, string deployment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration["Assistant:ResourceName"]))
        {
            throw new InvalidOperationException(
                "Claude is not configured: set Assistant:ResourceName (see tests/MyTodoApp.AssistantEvals/README.md).");
        }

        var settings = new ConfigurationBuilder()
            .AddConfiguration(configuration)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Assistant:Model"] = deployment,

                // Never the scripted model: the evals are for the real one.
                ["Assistant:UseFakeModel"] = "false",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IHostEnvironment>(new DevelopmentEnvironment());
        services.AddInfrastructure(settings);

        var provider = services.BuildServiceProvider();
        try
        {
            return new ClaudeModel(provider, provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey));
        }
        catch
        {
            provider.Dispose();
            throw;
        }
    }

    public void Dispose() => _services.Dispose();

    private sealed class DevelopmentEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "MyTodoApp.AssistantEvals";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
