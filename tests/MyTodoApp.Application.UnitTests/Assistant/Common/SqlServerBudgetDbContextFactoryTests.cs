using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class SqlServerBudgetDbContextFactoryTests
{
    // Never opened: creating an execution strategy needs no connection.
    private const string UnusedConnectionString = "Server=unused;Database=unused;";

    [Fact]
    public void CreateForReserve_SqlServer_RetriesOnFailure()
    {
        using var context = CreateFactory(UnusedConnectionString).CreateForReserve();

        Assert.True(context.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public void CreateForSettle_SqlServer_DoesNotRetry()
    {
        using var context = CreateFactory(UnusedConnectionString).CreateForSettle();

        Assert.False(context.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public void CreateForReserve_NoConnectionString_Throws()
    {
        var factory = CreateFactory(connectionString: null);

        Assert.Throws<InvalidOperationException>(() => factory.CreateForReserve());
    }

    private static SqlServerBudgetDbContextFactory CreateFactory(string? connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:AppDb"] = connectionString })
            .Build();
        return new SqlServerBudgetDbContextFactory(configuration, TimeProvider.System);
    }
}
