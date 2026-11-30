using System.Data.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Simulates the same user writing on another device, deterministically (#70): right before the API runs a command
/// that <paramref name="matches"/> (e.g. <see cref="DeletesFrom"/>), it runs <see cref="Sql"/> on a separate
/// connection (its own committed transaction). Set <see cref="Sql"/> after the test data exists. Fires on the first matching command only, or on every one when
/// <paramref name="everyTime"/> is set (e.g. on every retry).
/// </summary>
public sealed class ConcurrentWriteInterceptor(
    string connectionString,
    Func<string, bool> matches,
    bool everyTime = false) : DbCommandInterceptor
{
    private int _fired;

    /// <summary>
    /// Matches a <c>DELETE</c> on <paramref name="table"/>: <c>ExecuteDelete</c>'s <c>DELETE FROM [t] FROM [Tasks] AS [t]</c>
    /// as well as <c>SaveChanges</c>' <c>DELETE FROM [Tasks]</c> (<c>[Tasks]</c> does not match <c>[TaskLists]</c>).
    /// </summary>
    public static Func<string, bool> DeletesFrom(string table) =>
        sql => sql.StartsWith("DELETE", StringComparison.Ordinal)
            && sql.Contains($"FROM [{table}]", StringComparison.Ordinal);

    /// <summary>The other device's write; nothing runs while it is <c>null</c>.</summary>
    public string? Sql { get; set; }

    /// <summary>How many times <see cref="Sql"/> ran.</summary>
    public int Fired => Volatile.Read(ref _fired);

    /// <summary>A host (sharing the factory's database) whose <see cref="AppDbContext"/> uses this interceptor.</summary>
    public WebApplicationFactory<Program> CreateHost(ApiFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(this))));

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await BeforeAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await BeforeAsync(command, cancellationToken);
        return result;
    }

    private async Task BeforeAsync(DbCommand command, CancellationToken ct)
    {
        // EF prefixes SaveChanges batches with SET statements; match the first statement that does the work.
        var sql = string.Join(
            '\n',
            command.CommandText.Split('\n').Where(line => !line.TrimStart().StartsWith("SET ", StringComparison.Ordinal)));
        if (Sql is null || !matches(sql.TrimStart()) || (!everyTime && Fired > 0))
        {
            return;
        }

        Interlocked.Increment(ref _fired);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var concurrent = connection.CreateCommand();
        concurrent.CommandText = Sql;
        // Fails fast instead of hanging if the test's write ever waited for the API's own locks.
        concurrent.CommandTimeout = 10;
        await concurrent.ExecuteNonQueryAsync(ct);
    }
}
