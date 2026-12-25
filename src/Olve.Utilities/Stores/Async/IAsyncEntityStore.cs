using Olve.Results;
using Olve.Utilities.Lookup;
using Olve.Utilities.Paginations;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An entity store whose data may live outside the process: in memory, SQLite, MongoDB or PostgreSQL behind one
/// contract. Design proposal; see <c>docs/design/async-entity-store.md</c>.
/// <para>
/// Reads go by id or through an index declared up front in <see cref="Schema"/>. There is no arbitrary predicate
/// and no "list everything into memory": every query is answered from a database index on every backend. The one
/// full pass, <see cref="StreamAllAsync"/>, is explicit and streams in chunks. A query on an index that is not in
/// <see cref="Schema"/> throws <see cref="ArgumentException"/>; a query on an index that is not
/// <see cref="IndexState.Ready"/> throws <see cref="IndexNotReadyException"/>.
/// </para>
/// <para>
/// The store never changes its storage layout: tables, index columns, backfills and drops belong to the backend's
/// <see cref="IEntityStoreSchemaManager"/>. Writes fill the columns of every declared index that exists, ready or
/// still building. A write that would set a new key in a unique index that is not ready fails with
/// <see cref="IndexNotReadyProblem"/>, because the database's constraint can't see every row's key; a write that
/// keeps the entity's key in such an index leaves that index's stored columns as they are, so it neither fails nor
/// fills them (the schema manager's catch-up does). The store reads index states at open, again after a write hits
/// a not-ready index (at most once a second) and every 30 seconds on the app's <see cref="TimeProvider"/>, so an
/// index the manager made ready stops refusing keys without a restart.
/// </para>
/// <para>
/// Entities are immutable values (records changed with <c>with</c>). Every backend returns its own copy: a read and
/// every input to a <see cref="MutateAsync"/> delegate are deserialized from the stored bytes, so mutating one
/// changes nothing stored, in memory as in SQLite. They are stored as JSON written with the
/// schema's <see cref="System.Text.Json.Serialization.Metadata.JsonTypeInfo{T}"/>, so the store is Native AOT
/// capable: no reflection serialization and no runtime expression compilation.
/// </para>
/// <para>
/// <b>No-op rule.</b> With <c>S(x)</c> the UTF-8 bytes of <c>JsonSerializer.SerializeToUtf8Bytes(x, typeInfo)</c>
/// under the schema's type info, a write of <c>next</c> over a current entity is a no-op exactly when
/// <c>S(next)</c> equals <c>S(current)</c>, where <c>current</c> is the stored document deserialized with the
/// same type info. Both sides are serialized by the same code, so the stored bytes themselves are never compared:
/// legacy formatting, unknown properties the type doesn't map and properties written by older code don't count.
/// A no-op writes nothing, keeps the version and reports nothing, so it does not rewrite a legacy document; the
/// next real change does, from <c>S(next)</c> (dropping unknown properties unless the type has
/// <c>[JsonExtensionData]</c>). A converter that is not round-trip stable can make an unchanged value look
/// changed, which costs one extra write and event, never a lost one. The rule is the same on every backend; it is
/// deliberately not record equality.
/// </para>
/// <para>
/// <b>Versions.</b> Every committed change, deletes included, draws a fresh number from one sequence per store and
/// segment, after the read it is based on and anew for every retry. A conditional write compares the version it
/// read, so a delete and re-add in between (a new version) is a conflict, never mistaken for the row it read.
/// </para>
/// <para>
/// Every write is checked per entity: a batch never fails as a whole, each entity succeeds or fails as the same
/// single call would have (multi-entity transactions are Stores v2, #96). Writing a key a selector or codec can't
/// store (it throws, or a double is NaN) fails that entity with <see cref="InvalidIndexKeyProblem"/>. Batches
/// split themselves into statements the backend accepts (parameter limits); callers need not chunk.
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
    /// Fires after each commit, with every entity that commit changed, before the next statement runs: once for a
    /// single write, once per committed statement or transaction of a batch (a batch that fits one commit fires
    /// once), and once per chunk for <see cref="MutateWhereAsync"/> and <see cref="DeleteWhereAsync"/>. So a call
    /// that fails or is cancelled partway has already reported everything it committed, and memory stays bounded.
    /// Runs synchronously on the writing thread, so keep handlers cheap and bridge to a channel for slow work (SSE).
    /// No-op writes, declined mutations and missing ids are not reported. Covers this store's own writes in this
    /// process only. Calls from different threads can deliver their changes out of order;
    /// <see cref="EntityChange{T,TId}.Version"/> orders the changes of each entity.
    /// </summary>
    Event<IReadOnlyList<EntityChange<T, TId>>> Changed { get; }

    // ---- Single entity -------------------------------------------------------------------------------------

    /// <summary>Gets the entity with <paramref name="id"/>, or <see langword="null"/> if absent.</summary>
    ValueTask<T?> GetAsync(TId id, CancellationToken ct = default);

    /// <summary>
    /// Adds <paramref name="entity"/> only if its id is absent. Fails with <see cref="EntityExistsProblem"/> if it
    /// is present (whichever way the backend detects it: a primary-key violation is this problem, never a unique
    /// index problem), with <see cref="UniqueIndexViolationProblem"/> if a unique index already holds one of its
    /// keys, and with <see cref="IndexNotReadyProblem"/> if one of those unique indexes is not ready. The check and
    /// the insert are one atomic step.
    /// </summary>
    ValueTask<Result> AddAsync(T entity, CancellationToken ct = default);

    /// <summary>
    /// Inserts or replaces <paramref name="entity"/>. A value equal to the stored one under the no-op rule writes
    /// nothing and reports no change. The reported <see cref="EntityChange{T,TId}.Before"/> is the value this write
    /// replaced. On SQLite the read and the write share one <c>BEGIN IMMEDIATE</c> transaction, so Set never conflicts
    /// and never retries. On a backend whose read runs outside the write's transaction, the store writes only if the
    /// version is unchanged and retries otherwise, as <see cref="MutateAsync"/> does. Fails with
    /// <see cref="UniqueIndexViolationProblem"/> if another entity holds one of its unique keys, with
    /// <see cref="IndexNotReadyProblem"/> if it changes a key in a unique index that is not ready, and with
    /// <see cref="ConcurrencyConflictProblem"/> when such a backend could not commit within the retry budget. If the entity is
    /// deleted between the read and the write, the retry finds it absent and adds it (an Added change with no
    /// <c>Before</c>): Set means "make it this value".
    /// </summary>
    ValueTask<Result> SetAsync(T entity, CancellationToken ct = default);

    /// <summary>
    /// Atomically read-modify-write the entity with <paramref name="id"/> and return the committed value.
    /// <paramref name="change"/> may run more than once (optimistic concurrency: a conflicting write makes the
    /// store re-read and retry), so it must be a pure function of its input. It may decline by returning a
    /// failed result, which is returned as is and writes nothing. A plain <c>e =&gt; e with { … }</c> converts
    /// implicitly. Fails with <see cref="NotFoundProblem"/> if the entity is absent, also when it is deleted between
    /// the read and the write (a re-add in between is a conflict and is retried against the new entity), and with
    /// <see cref="ConcurrencyConflictProblem"/> when it could not commit within the store's retry budget.
    /// </summary>
    ValueTask<Result<T>> MutateAsync(TId id, Func<T, Result<T>> change, CancellationToken ct = default);

    /// <summary>Removes the entity with <paramref name="id"/>.</summary>
    ValueTask<DeletionResult> DeleteAsync(TId id, CancellationToken ct = default);

    // ---- Batches: one round trip to read, one to write, per backend statement limit ------------------------

    /// <summary>
    /// Gets the entities with <paramref name="ids"/>: one read (<c>WHERE id IN (…)</c>) per statement the backend
    /// accepts. Absent ids are left out; the result is in no particular order; duplicate ids are read once. At
    /// most <see cref="StoreOpenOptions.MaxBatchSize"/> ids, or <see cref="ArgumentOutOfRangeException"/>; page
    /// larger sets through an index instead.
    /// </summary>
    ValueTask<IReadOnlyList<T>> GetManyAsync(IReadOnlyCollection<TId> ids, CancellationToken ct = default);

    /// <summary>
    /// <see cref="SetAsync"/> for many entities, in as few statements as the backend allows; each entity succeeds or
    /// fails on its own, as the same single call would have. The result at position <c>i</c> belongs to
    /// <c>entities[i]</c>. Entities with the same id are applied in input order, as consecutive single calls would
    /// be. At most <see cref="StoreOpenOptions.MaxBatchSize"/> entities, or <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    ValueTask<IReadOnlyList<Result>> SetManyAsync(IReadOnlyList<T> entities, CancellationToken ct = default);

    /// <summary>
    /// <see cref="MutateAsync"/> applied to every id in <paramref name="ids"/>: one read with versions, the
    /// delegates in the app, one batched write checked per row, and only conflicted rows re-read and retried.
    /// The result at position <c>i</c> belongs to <c>ids[i]</c>. A repeated id is applied once per occurrence, in
    /// order, each on the previous result, as consecutive single calls would be. At most
    /// <see cref="StoreOpenOptions.MaxBatchSize"/> ids.
    /// </summary>
    ValueTask<IReadOnlyList<Result<T>>> MutateManyAsync(
        IReadOnlyList<TId> ids, Func<T, Result<T>> change, CancellationToken ct = default);

    /// <summary>
    /// <see cref="MutateAsync"/> applied to what <paramref name="query"/> matches, read by keyset in chunks and
    /// written one transaction per chunk, so a large match never sits in memory and a failure keeps the chunks
    /// already committed. Returns a <see cref="BulkMutationResult{TId}"/>: committed, declined and failed counts, and
    /// a sample of up to 100 failures with their problems (a unique violation, an invalid key, a refused key, an
    /// exhausted retry budget); the pass continues past a failed entity. The pass has <see cref="StreamAsync"/>'s guarantees:
    /// on an index whose sort key the mutation changes, an entity moved ahead of the cursor is seen again (and
    /// mutated again, so make the change idempotent or filter on the old key), one moved behind it is not. Declined
    /// and no-op entities are skipped; an entity whose version changed between read and write is re-read and
    /// skipped if it no longer matches.
    /// </summary>
    ValueTask<BulkMutationResult<TId>> MutateWhereAsync(
        EntityQuery<T> query, Func<T, Result<T>> change, CancellationToken ct = default);

    /// <summary>
    /// <see cref="DeleteAsync"/> for many ids, in as few statements as the backend allows. The result at position
    /// <c>i</c> belongs to <c>ids[i]</c>; a repeated id deletes once and reports not-found after that. At most
    /// <see cref="StoreOpenOptions.MaxBatchSize"/> ids.
    /// </summary>
    ValueTask<IReadOnlyList<DeletionResult>> DeleteManyAsync(IReadOnlyList<TId> ids, CancellationToken ct = default);

    /// <summary>
    /// Deletes what <paramref name="query"/> matches, one transaction per chunk, and returns how many rows were
    /// deleted: e.g. retention of finished runs older than a cut-off through an ordered index. Each delete is
    /// conditional on the version read; a row changed since is re-read and deleted only if it still matches, so an
    /// entity that stopped matching is kept and <c>Before</c> is always the value deleted. Entities that start
    /// matching during the pass behind the cursor are not deleted; run it again to catch them.
    /// </summary>
    ValueTask<long> DeleteWhereAsync(EntityQuery<T> query, CancellationToken ct = default);

    // ---- Queries: through declared indexes only ------------------------------------------------------------

    /// <summary>
    /// Returns one slice of what <paramref name="query"/> matches, in the query's order, with the total count of
    /// matches. Costs two index reads (the page and a count). Deep offsets get slower on every database backend
    /// (the skipped rows are still walked), so an offset past <see cref="StoreOpenOptions.MaxOffset"/> (10,000 by
    /// default), a limit past <see cref="StoreOpenOptions.MaxLimit"/> (1,000) or below 1, or a negative offset
    /// throws <see cref="ArgumentOutOfRangeException"/>; for a full pass use <see cref="StreamAsync"/>.
    /// <see cref="Slice{T}.TotalCount"/> is an <see langword="int"/> and saturates at
    /// <see cref="int.MaxValue"/>; use <see cref="CountAsync"/> for an exact count.
    /// </summary>
    ValueTask<Slice<T>> QueryAsync(EntityQuery<T> query, OffsetPagination page, CancellationToken ct = default);

    /// <summary>
    /// Returns the first entity <paramref name="query"/> matches in its order, or <see langword="null"/>: a
    /// unique-index lookup, or the top of an ordered index (e.g. the highest run number of a pipeline).
    /// </summary>
    ValueTask<T?> FirstAsync(EntityQuery<T> query, CancellationToken ct = default);

    /// <summary>
    /// Counts what <paramref name="query"/> matches, from the index alone. A count of a whole index is an index
    /// scan, linear in its size.
    /// </summary>
    ValueTask<long> CountAsync(EntityQuery<T> query, CancellationToken ct = default);

    /// <summary>
    /// Streams what <paramref name="query"/> matches in its order, fetched in chunks by keyset: each chunk
    /// continues after the (sort key, id) of the last entity of the previous one, so no transaction or cursor is
    /// held between chunks and no offset is re-walked. Not a snapshot. An entity whose position in the order does
    /// not change during the pass appears exactly once if it is present throughout, and maybe if it is added or
    /// removed during it. An entity whose sort key changes during the pass may be missed (moved behind the cursor)
    /// or appear twice (moved ahead of it); that holds on every backend. Id order, and sort keys the app never
    /// changes (a run number, a creation time), keep the exactly-once guarantee.
    /// </summary>
    IAsyncEnumerable<T> StreamAsync(EntityQuery<T> query, CancellationToken ct = default);

    /// <summary>
    /// Streams every entity in id order, by keyset on the primary key, with <see cref="StreamAsync"/>'s guarantees
    /// (ids never change, so each entity present throughout appears exactly once). The one full pass.
    /// </summary>
    IAsyncEnumerable<T> StreamAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Streams the distinct keys present in <paramref name="index"/>, in key order, from the index alone: e.g.
    /// every pipeline that has runs.
    /// </summary>
    IAsyncEnumerable<TKey> DistinctKeysAsync<TKey>(IKeyedIndex<T, TKey> index, CancellationToken ct = default);
}
