using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Infrastructure.Assistant;

/// <summary>
/// The budget's contexts on SQL Server, with the app's connection string (read when the first context is created).
/// </summary>
internal sealed class SqlServerBudgetDbContextFactory(IConfiguration configuration, TimeProvider timeProvider)
    : IBudgetDbContextFactory
{
    private readonly Lazy<DbContextOptions<AppDbContext>> _withRetry = new(() => Build(configuration, retry: true));
    private readonly Lazy<DbContextOptions<AppDbContext>> _withoutRetry = new(() => Build(configuration, retry: false));

    public AppDbContext CreateForReserve() => new(_withRetry.Value, timeProvider);

    public AppDbContext CreateForSettle() => new(_withoutRetry.Value, timeProvider);

    private static DbContextOptions<AppDbContext> Build(IConfiguration configuration, bool retry)
    {
        var connectionString = configuration.GetConnectionString(SqlServerOptions.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string 'ConnectionStrings:{SqlServerOptions.ConnectionStringName}' is not configured.");
        }

        var builder = new DbContextOptionsBuilder<AppDbContext>();
        if (retry)
        {
            builder.UseAppSqlServer(connectionString);
        }
        else
        {
            builder.UseSqlServer(connectionString);
        }

        return builder.Options;
    }
}
