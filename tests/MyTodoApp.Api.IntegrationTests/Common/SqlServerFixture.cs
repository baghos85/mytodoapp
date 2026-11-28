using Microsoft.Data.SqlClient;
using MyTodoApp.Api.IntegrationTests.Common;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(SqlServerFixture))]

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// One SQL Server container for the whole test assembly (ADR-022, SPEC 10.12). Each <see cref="ApiFactory"/>
/// (one per test class) gets its own database on it through <see cref="CreateDatabaseConnectionString"/>.
/// Needs Docker; the first run pulls the image (~1.5 GB).
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2022-latest";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>
    /// A connection string for a new, not yet existing database (<c>MyTodoApp_&lt;guid&gt;</c>);
    /// <c>Database.MigrateAsync()</c> creates it.
    /// </summary>
    public string CreateDatabaseConnectionString() =>
        new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = "MyTodoApp_" + Guid.NewGuid().ToString("N"),
        }.ConnectionString;
}
