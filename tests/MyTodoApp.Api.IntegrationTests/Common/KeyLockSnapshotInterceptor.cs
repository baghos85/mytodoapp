using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Just before every commit, records the key locks the committing transaction holds (<c>sys.dm_tran_locks</c> for
/// its own session). At that point the transaction still holds every lock it took, so tests can assert which rows
/// and key ranges a write locks (#70). Register with
/// <c>services.ConfigureDbContext&lt;AppDbContext&gt;(o =&gt; o.AddInterceptors(interceptor))</c>.
/// </summary>
public sealed class KeyLockSnapshotInterceptor : DbTransactionInterceptor
{
    private const string Sql = """
        SELECT l.request_mode, OBJECT_NAME(p.object_id), i.name
        FROM sys.dm_tran_locks AS l
        JOIN sys.partitions AS p ON p.hobt_id = l.resource_associated_entity_id
        JOIN sys.indexes AS i ON i.object_id = p.object_id AND i.index_id = p.index_id
        WHERE l.request_session_id = @@SPID AND l.resource_database_id = DB_ID() AND l.resource_type = 'KEY'
        """;

    private readonly ConcurrentQueue<KeyLock> _locks = new();

    /// <summary>Key locks held at commit time by every transaction committed since the last <see cref="Clear"/>.</summary>
    public IReadOnlyList<KeyLock> Locks => [.. _locks];

    public void Clear() => _locks.Clear();

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = Sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            _locks.Enqueue(new KeyLock(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return result;
    }

    public sealed record KeyLock(string Mode, string Table, string Index);
}
