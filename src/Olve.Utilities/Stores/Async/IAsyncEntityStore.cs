using Olve.Results;
using Olve.Utilities.Lookup;
using Olve.Utilities.Paginations;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An entity store whose data may live outside the process: in memory, SQLite, MongoDB or PostgreSQL behind one
/// contract. Design proposal; see <c>docs/design/async-entity-store.md</c>.
/// <para>
/// Reads go by id or through an index declared up front in <see cref="Schema"/>. There is no arbitrary predicate
/// and no "list everything into memory": every query is backed by a database index on every backend, so none of
/// them is a hidden full scan. The one full pass, <see cref="StreamAsync"/> over <see cref="EntityQuery{T}.All"/>,
/// is explicit and streams in chunks. A query on an index that is not <see cref="IndexState.Ready"/> throws
/// <see cref="IndexNotReadyException"/>.
/// </para>
/// <para>
/// The store never changes its storage layout: tables, index columns, backfills and drops belong to the backend's
/// <see cref="IEntityStoreSchemaManager"/>. Writes fill the columns of every declared index that exists, ready or
/// still building.
/// </para>
/// <para>
/// Entities are immutable values (records changed with <c>with</c>). They are stored as JSON written with the
/// schema's <see cref="System.Text.Json.Serialization.Metadata.JsonTypeInfo{T}"/>, so the store is Native AOT
/// capable: no reflection serialization and no runtime expression compilation.
/// </para>
/// <para>
/// Every write is checked per entity: a batch never fails as a whole, each entity succeeds or fails as the same
/// single call would have (multi-entity transactions are Stores v2, #96). <see cref="Changed"/> fires after the
/// write committed, before the call returns.
/// </para>
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
public interface IAsyncEntityStore<T, TId>
    where T : class, IHasId<TId>
    where TId : notnull
{
    /// <summary>The schema this store was opened with: its name, serialization, id codec and indexes.</summary>
    EntitySchema<T, TId> Schema { get; }

    /// <summary>
    /// Fires after a write commits, once per write call, with every entity that call changed (one change for a
    /// single write, many for a batch). Runs synchronously on the writing thread before the write returns, so
    /// keep handlers cheap and bridge to a channel for slow work (SSE). Writes that changed nothing (an equal
    /// value, a declined mutation, a missing id) are not reported. Calls from different threads can deliver their
    /// changes out of order; <see cref="EntityChange{T,TId}.Version"/> orders the changes of one entity.
    /// </summary>
    Event<IReadOnlyList<EntityChange<T, TId>>> Changed { get; }

    // ---- Single entity -------------------------------------------------------------------------------------

    /// <summary>Gets the entity with <paramref name="id"/>, or <see langword="null"/> if absent.</summary>
    ValueTask<T?> GetAsync(TId id, CancellationToken ct = default);

    /// <summary>
    /// Adds <paramref name="entity"/> only if its id is absent. Fails with <see cref="EntityExistsProblem"/> if it
    /// is present, or <see cref="UniqueIndexViolationProblem"/> if a unique index already holds its key. The check
    /// and the insert are one atomic step.
    /// </summary>
    ValueTask<Result> AddAsync(T entity, CancellationToken ct = default);

    /// <summary>
    /// Inserts or replaces <paramref name="entity"/>. Writing a value equal to the stored one (same JSON) is a
    /// no-op and reports no change. Fails with <see cref="UniqueIndexViolationProblem"/> if another entity holds
    /// one of its unique keys.
    /// </summary>
    ValueTask<Result> SetAsync(T entity, CancellationToken ct = default);

    /// <summary>
    /// Atomically read-modify-write the entity with <paramref name="id"/> and return the committed value.
    /// <paramref name="change"/> may run more than once (optimistic concurrency: a conflicting write makes the
    /// store re-read and retry), so it must be a pure function of its input. It may decline by returning a
    /// failed result, which is returned as is and writes nothing. A plain <c>e =&gt; e with { … }</c> converts
    /// implicitly. Fails with <see cref="NotFoundProblem"/> if the entity is absent, and with
    /// <see cref="ConcurrencyConflictProblem"/> when it could not commit within the store's retry budget.
    /// </summary>
    ValueTask<Result<T>> MutateAsync(TId id, Func<T, Result<T>> change, CancellationToken ct = default);

    /// <summary>Removes the entity with <paramref name="id"/>.</summary>
    ValueTask<DeletionResult> DeleteAsync(TId id, CancellationToken ct = default);

    // ---- Batches: one round trip to read, one to write, whatever the count ---------------------------------

    /// <summary>
    /// Gets the entities with <paramref name="ids"/>: one read (<c>WHERE id IN (…)</c>) for the whole set.
    /// Absent ids are left out; the result is in no particular order.
    /// </summary>
    ValueTask<IReadOnlyList<T>> GetManyAsync(IReadOnlyCollection<TId> ids, CancellationToken ct = default);

    /// <summary>
    /// <see cref="SetAsync"/> for many entities in one write. The result at position <c>i</c> belongs to
    /// <c>entities[i]</c>; one entity's failure does not fail the others.
    /// </summary>
    ValueTask<IReadOnlyList<Result>> SetManyAsync(IReadOnlyList<T> entities, CancellationToken ct = default);

    /// <summary>
    /// <see cref="MutateAsync"/> applied to every id in <paramref name="ids"/>: one read with versions, the
    /// delegates in the app, one batched write checked per row, and only conflicted rows re-read and retried.
    /// The result at position <c>i</c> belongs to <c>ids[i]</c>.
    /// </summary>
    ValueTask<IReadOnlyList<Result<T>>> MutateManyAsync(
        IReadOnlyList<TId> ids, Func<T, Result<T>> change, CancellationToken ct = default);

    /// <summary>
    /// <see cref="MutateAsync"/> applied to every entity <paramref name="query"/> matches, read and written in
    /// chunks so a large match never sits in memory at once. Returns how many entities changed. Declined and
    /// unchanged entities are skipped; an entity that stops matching between the read and the write is skipped.
    /// </summary>
    ValueTask<int> MutateWhereAsync(EntityQuery<T> query, Func<T, Result<T>> change, CancellationToken ct = default);

    /// <summary>
    /// <see cref="DeleteAsync"/> for many ids in one write. The result at position <c>i</c> belongs to
    /// <c>ids[i]</c>.
    /// </summary>
    ValueTask<IReadOnlyList<DeletionResult>> DeleteManyAsync(IReadOnlyList<TId> ids, CancellationToken ct = default);

    /// <summary>
    /// Deletes every entity <paramref name="query"/> matches, in chunks, and returns how many were deleted:
    /// e.g. retention of finished runs older than a cut-off through an ordered index.
    /// </summary>
    ValueTask<int> DeleteWhereAsync(EntityQuery<T> query, CancellationToken ct = default);

    // ---- Queries: through declared indexes only ------------------------------------------------------------

    /// <summary>
    /// Returns one slice of what <paramref name="query"/> matches, in the query's order, with the total count of
    /// matches. Costs two index reads (the page and a count). Deep offsets get slower on every database backend
    /// (the skipped rows are still walked); for a full pass use <see cref="StreamAsync"/>.
    /// </summary>
    ValueTask<Slice<T>> QueryAsync(EntityQuery<T> query, OffsetPagination page, CancellationToken ct = default);

    /// <summary>
    /// Returns the first entity <paramref name="query"/> matches in its order, or <see langword="null"/>: a
    /// unique-index lookup, or the top of an ordered index (e.g. the highest run number of a pipeline).
    /// </summary>
    ValueTask<T?> FirstAsync(EntityQuery<T> query, CancellationToken ct = default);

    /// <summary>Counts what <paramref name="query"/> matches, from the index alone.</summary>
    ValueTask<long> CountAsync(EntityQuery<T> query, CancellationToken ct = default);

    /// <summary>
    /// Streams everything <paramref name="query"/> matches in its order, fetched in chunks by keyset (each chunk
    /// continues after the last key of the previous one, so no transaction or cursor is held between chunks and
    /// no offset is re-walked). Not a snapshot: entities written during the pass may or may not appear, but none
    /// appears twice and none present throughout is missed.
    /// </summary>
    IAsyncEnumerable<T> StreamAsync(EntityQuery<T> query, CancellationToken ct = default);

    /// <summary>
    /// Streams the distinct keys present in <paramref name="index"/>, in key order, from the index alone: e.g.
    /// every pipeline that has runs.
    /// </summary>
    IAsyncEnumerable<TKey> DistinctKeysAsync<TKey>(IKeyedIndex<T, TKey> index, CancellationToken ct = default);
}
