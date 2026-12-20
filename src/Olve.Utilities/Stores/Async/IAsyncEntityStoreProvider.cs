using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A backend: opens stores on one database (an in-memory catalogue, a SQLite file, a MongoDB database, a
/// PostgreSQL database) as one app instance.
/// <para>
/// It never changes the storage layout; that is the backend's <see cref="IEntityStoreSchemaManager"/>. Opening only
/// checks that the layout the code declares is there. The provider also registers this instance in the store's
/// meta records, with the index versions it writes and its schema generation, and keeps a heartbeat there while
/// it lives, so the schema manager knows when every live instance writes a new index and when no live instance
/// declares an old one. Disposing it removes the registration at once; a crashed instance expires with its
/// heartbeat and the manager deletes its row. Each provider takes an optional stable instance id (e.g. the pod
/// name, or a fixed name for a single replica): an instance that restarts under the same id replaces its own row
/// instead of waiting for the old one to expire.
/// </para>
/// </summary>
public interface IAsyncEntityStoreProvider : IAsyncDisposable
{
    /// <summary>
    /// Opens the store of <paramref name="schema"/> in <paramref name="segment"/>. Each segment is separate storage
    /// with the same schema: a table in SQLite or PostgreSQL, a collection in MongoDB, a separate dictionary in
    /// memory. Queries never cross segments.
    /// <para>
    /// The store must exist and every declared index must be at least <see cref="IndexState.Building"/>; otherwise
    /// this throws <see cref="StoreSchemaNotReadyException"/> or waits, per <paramref name="options"/>. Queries on
    /// an index that is not ready throw <see cref="IndexNotReadyException"/>.
    /// </para>
    /// </summary>
    ValueTask<IAsyncEntityStore<T, TId>> OpenAsync<T, TId>(
        EntitySchema<T, TId> schema,
        StoreSegment segment = default,
        StoreOpenOptions? options = null,
        CancellationToken ct = default)
        where T : class, IHasId<TId>
        where TId : notnull;
}
