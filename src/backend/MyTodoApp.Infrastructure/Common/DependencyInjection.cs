using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Assistant;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Infrastructure.Common;

public static class DependencyInjection
{
    public const string DataProtectionApplicationName = "MyTodoApp";

    /// <summary>
    /// The framework's hosted service that loads the Data Protection key ring before the server starts listening
    /// (an internal type, so it is matched by name).
    /// </summary>
    public const string DataProtectionPreloadServiceName =
        "Microsoft.AspNetCore.DataProtection.Internal.DataProtectionHostedService";

    /// <summary>
    /// Registers the Infrastructure layer: <see cref="AppDbContext"/> on SQL Server (connection string
    /// <c>ConnectionStrings:AppDb</c>, read when the first context is created), <see cref="IAppDbContext"/>, and
    /// Data Protection with its key ring in the database (ADR-020), <see cref="IIdentityService"/>, and the assistant's
    /// settings (<see cref="AssistantOptions"/>, checked at start-up), <see cref="IAssistantAccess"/> and
    /// <see cref="IAssistantBudget"/>, the model (<see cref="AssistantModel.ServiceKey"/>) and the assistant's
    /// pipeline (the <see cref="IChatClient"/> without a key).
    /// Requires a <see cref="TimeProvider"/>, and Identity's <c>UserManager&lt;User&gt;</c> (registered by the Api's
    /// <c>AuthSetup</c> with <c>AddIdentityCore&lt;User&gt;().AddEntityFrameworkStores&lt;AppDbContext&gt;()</c>).
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddDbContext<AppDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(SqlServerOptions.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string 'ConnectionStrings:{SqlServerOptions.ConnectionStringName}' is not configured.");
            }

            options.UseAppSqlServer(connectionString);
        });
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());

        // Cookies survive restarts, scale-to-zero and new revisions; replicas share one key ring.
        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<AppDbContext>();

        services.AddScoped<IIdentityService, IdentityService>();

        // SPEC 11.11: invalid settings, or the fake model outside Development, stop the API at start-up.
        services.AddOptions<AssistantOptions>()
            .Bind(configuration.GetSection(AssistantOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate<IHostEnvironment>(
                (options, environment) => !options.UseFakeModel || environment.IsDevelopment(),
                "Assistant:UseFakeModel is only allowed in Development.")
            .ValidateOnStart();

        // SPEC 11.11: Claude's settings. A resource without a model, or (outside Development) without the managed
        // identity's client id, stops the API at start-up.
        services.AddOptions<ClaudeOptions>()
            .Bind(configuration.GetSection(ClaudeOptions.SectionName))
            .Validate(
                claude => !claude.IsConfigured || !string.IsNullOrWhiteSpace(claude.Model),
                "Assistant:Model is required when Assistant:ResourceName is set.")
            .Validate<IHostEnvironment>(
                (claude, environment) => !claude.IsConfigured
                    || environment.IsDevelopment()
                    || !string.IsNullOrWhiteSpace(claude.ManagedIdentityClientId),
                "Assistant:ManagedIdentityClientId is required outside Development when Assistant:ResourceName is set.")
            .ValidateOnStart();

        services.AddSingleton<IAssistantAccess, AssistantAccess>();

        // The configuration passed in, like AddDbContext above (the connection string is read on first use).
        services.AddSingleton<IBudgetDbContextFactory>(provider =>
            new SqlServerBudgetDbContextFactory(configuration, provider.GetRequiredService<TimeProvider>()));

        services.AddSingleton<IAssistantBudget, AssistantBudget>();

        // Layer 3 of the pipeline (SPEC 11.2), always through a factory that reads the settings: the scripted model in
        // Development; Claude when it is configured; otherwise one that can be created, so the API starts, but not
        // called. Singleton, like the pipeline that will use it.
        services.AddKeyedSingleton<IChatClient>(AssistantModel.ServiceKey, (provider, _) =>
        {
            if (provider.GetRequiredService<IOptions<AssistantOptions>>().Value.UseFakeModel)
            {
                return new ScriptedChatClient();
            }

            var claude = provider.GetRequiredService<IOptions<ClaudeOptions>>().Value;
            return claude.IsConfigured
                ? ClaudeChatClient.Create(
                    claude,
                    provider.GetRequiredService<IHostEnvironment>(),
                    provider.GetRequiredService<ILogger<ClaudeChatClient>>())
                : new NotConfiguredChatClient();
        });

        // The pipeline (SPEC 11.2): function invocation → budget → model. Singleton like the model: a layer disposes
        // the one below it, so a shorter-lived pipeline would dispose the shared model.
        services.AddSingleton<IChatClient>(provider => AssistantChatPipeline.Create(
            provider.GetRequiredKeyedService<IChatClient>(AssistantModel.ServiceKey)
                .AsBuilder()
                .UseAssistantBudget()
                .Build(provider)));

        return services;
    }

    /// <summary>
    /// Removes the Data Protection key ring preload (#28): it reads the keys from SQL before the server listens, so a
    /// cold start with auto-paused SQL kept <c>/health</c> (and the startup probe) waiting for the resume. The key
    /// ring then loads on first use (the first cookie written or read), which waits for SQL like any other DB access.
    /// Call it after every other registration: <c>AddAuthentication()</c> and others call <c>AddDataProtection()</c>
    /// again, which re-adds the preload.
    /// </summary>
    public static IServiceCollection RemoveDataProtectionStartupPreload(this IServiceCollection services)
    {
        for (var i = services.Count - 1; i >= 0; i--)
        {
            var descriptor = services[i];
            if (descriptor.ServiceType == typeof(IHostedService)
                && !descriptor.IsKeyedService
                && descriptor.ImplementationType?.FullName == DataProtectionPreloadServiceName)
            {
                services.RemoveAt(i);
            }
        }

        return services;
    }
}
