using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A backend: opens stores on one database (an in-memory catalogue, a SQLite file, a MongoDB database, a
/// PostgreSQL database). Opening brings the storage in line with the schema: it creates the table or collection,
/// adds the columns and database indexes of new indexes, recomputes indexes whose version rose, and drops
/// indexes no longer declared.
/// </summary>
public interface IAsyncEntityStoreProvider
{
    /// <summary>
    /// Opens the store of <paramref name="schema"/> in <paramref name="segment"/>, migrating its storage first.
    /// Each segment is separate storage with the same schema: a table (or file) in SQLite, a table in PostgreSQL,
    /// a collection in MongoDB, a separate dictionary in memory. Queries never cross segments.
    /// </summary>
    ValueTask<IAsyncEntityStore<T, TId>> OpenAsync<T, TId>(
        EntitySchema<T, TId> schema, StoreSegment segment = default, CancellationToken ct = default)
        where T : class, IHasId<TId>
        where TId : notnull;
}
