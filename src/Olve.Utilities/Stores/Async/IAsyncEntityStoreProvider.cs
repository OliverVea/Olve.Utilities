using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A backend: opens stores on one database (an in-memory catalogue, a SQLite file, and later a MongoDB or
/// PostgreSQL database).
/// <para>
/// It never changes the storage layout; that is the backend's <see cref="IEntityStoreSchemaManager"/>. Opening only
/// checks that the layout the code declares is the one the manager last applied. Backends that support several
/// live instances of different releases (stages 3 and 4) also register each instance there; that is a backend
/// concern behind this same interface.
/// </para>
/// </summary>
public interface IAsyncEntityStoreProvider : IAsyncDisposable
{
    /// <summary>
    /// Opens the store of <paramref name="schema"/> in <paramref name="segment"/>. Each segment is separate storage
    /// with the same schema: a table in SQLite or PostgreSQL, a collection in MongoDB, a separate dictionary in
    /// memory. Queries never cross segments.
    /// <para>
    /// The store must exist, its recorded logical store and segment must match, and the index versions the code
    /// declares must be the store's target generation, each at least <see cref="IndexState.Building"/>. Otherwise
    /// this throws <see cref="StoreSchemaNotReadyException"/> naming each difference, or waits, per
    /// <paramref name="options"/>. So code of a release whose schemas were not applied last (an old process
    /// restarting after a newer release migrated) cannot open and write rows the new indexes would miss. Queries on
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
