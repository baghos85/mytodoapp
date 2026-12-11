using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Base <see cref="WebApplicationFactory{TEntryPoint}"/> for API integration tests: runs the real <c>Program</c>
/// (Development environment, so DI is validated on build) against a fresh, migrated SQL Server database on the
/// assembly's <see cref="SqlServerFixture"/> container, swaps in <see cref="Time"/> as the
/// <see cref="TimeProvider"/>, raises the auth and assistant rate limits and maps the test-only endpoints from <see cref="TestEndpoints"/>.
/// Use <see cref="AuthApi.CreateCookieClient(ApiFactory)"/> for signed-in requests.
/// Use one instance per test class (<c>IClassFixture</c>); the database is shared by the tests of that class, so
/// each test registers its own users.
/// </summary>
public class ApiFactory(SqlServerFixture sqlServer) : WebApplicationFactory<Program>, IAsyncLifetime
{
    public FixedTimeProvider Time { get; } = new();

    public string ConnectionString { get; } = sqlServer.CreateDatabaseConnectionString();

    /// <summary>Creates this class's database and applies all migrations (as the migration job does).</summary>
    public async ValueTask InitializeAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:AppDb", ConnectionString);
        // Every test client shares one (empty) client IP, so the auth rate limit is raised; the 429 tests lower it.
        builder.UseSetting("RateLimiting:Auth:PermitLimit", "100000");
        // The assistant's per-user limit too (SPEC 11.10); SendMessageRateLimitTests lower it.
        builder.UseSetting("RateLimiting:Assistant:PermitLimit", "100000");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IStartupFilter, TestEndpoints.StartupFilter>();
        });
    }
}
