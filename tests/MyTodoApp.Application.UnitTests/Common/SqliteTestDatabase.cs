using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyTodoApp.Infrastructure.Identity;
using MyTodoApp.Infrastructure.Persistence;

namespace MyTodoApp.Application.UnitTests.Common;

/// <summary>
/// The real <see cref="AppDbContext"/> on a private SQLite in-memory database (ADR-022, SPEC 10.12). The database
/// lives as long as this object: create one per test (e.g. as a field of the test class, which xUnit creates per
/// test) and dispose it. Use <see cref="CreateContext"/> for every unit of work, and a fresh context to assert what
/// was really saved. SQL Server-specific behaviour (case-insensitive uniqueness, cascades, filtered index,
/// migrations) is asserted in the integration tests, not here.
/// </summary>
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;

    public SqliteTestDatabase()
        : this(new FixedTimeProvider())
    {
    }

    public SqliteTestDatabase(FixedTimeProvider time)
    {
        Time = time;

        // The in-memory database exists while this connection is open.
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;

        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    /// <summary>The clock every context of this database uses; tests may change it.</summary>
    public FixedTimeProvider Time { get; }

    /// <summary>A new context over the same database (the caller disposes it).</summary>
    public AppDbContext CreateContext() => new(_options, Time);

    /// <summary>Adds a user (and so their Inbox, ADR-012) and returns the user's id.</summary>
    public async Task<Guid> AddUserAsync(CancellationToken ct)
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var user = new User
        {
            Email = email,
            UserName = email,
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
        };

        await using var context = CreateContext();
        context.Users.Add(user);
        await context.SaveChangesAsync(ct);
        return user.Id;
    }

    public void Dispose() => _connection.Dispose();
}
