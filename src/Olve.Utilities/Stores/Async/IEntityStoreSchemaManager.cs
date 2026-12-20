using Olve.Utilities.Lookup;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Owns a backend's storage layout, which stores only use: it creates tables or collections, tracks every index
/// version in a meta table, adds index columns, backfills them, marks them ready, verifies them against the
/// selectors and retires and drops the ones the release no longer declares. Each backend provides one next to its
/// <see cref="IAsyncEntityStoreProvider"/>.
/// <para>
/// It runs inside the app's own binary, because backfill and verification need the app's selectors: at startup
/// before the stores open, as a migrate command of the app's CLI, or as a pipeline step that runs that command
/// before a deploy. Give it credentials that may change the layout (DDL) and the stores credentials that may only
/// read and write rows.
/// </para>
/// <para>
/// <b>Lock.</b> Every mutating call holds the backend's migration lease: a row in the meta records with an owner,
/// an expiry and a fencing token that increases with every acquisition. In SQLite the lease is taken and renewed
/// in short <c>BEGIN IMMEDIATE</c> transactions (busy timeout 5 s), and every backfill, catch-up or rebuild chunk
/// checks the token <i>inside the same</i> <c>BEGIN IMMEDIATE</c> transaction as its writes. SQLite has one writer
/// at a time, so a manager that lost its lease can't commit anything after the next holder took it. Backends
/// without a single-writer database (stages 3 and 4) must make the token part of every manager write.
/// Concurrent managers queue; every call is idempotent and continues where the last run stopped.
/// </para>
/// <para>
/// <b>Target generation.</b> Each <see cref="ApplyAsync"/> records the index versions its schemas declare as the
/// store's target generation; the last call wins. An index version in the target is
/// <see cref="IndexState.Building"/> until every row has its values and its database index is built, then
/// <see cref="IndexState.Ready"/>. One that left the target is <see cref="IndexState.Retiring"/> and is dropped
/// after <see cref="SchemaApplyOptions.RetainRetiredFor"/>. Rolling back is applying the previous release's
/// schemas: its index versions re-enter the target and, if their columns were retained, come back with a catch-up
/// instead of a rebuild.
/// </para>
/// <para>
/// <b>Incarnations.</b> Each time the manager creates an index version's columns and database index, it records a
/// fresh incarnation id (the row id of the index record), and generation records list incarnation ids, not names
/// and fingerprints. Dropping the database index ends its incarnation. Adding the same version back later creates a
/// new incarnation that no old generation lists, so the backfill recomputes every row instead of trusting stamps
/// from before the drop; leftover columns of the same name are cleared before the new database index is created. A
/// rollback inside <see cref="SchemaApplyOptions.RetainRetiredFor"/> keeps the incarnation,
/// so it still needs only a catch-up. The manager stores each version's <see cref="EntityIndex.IdentityHash"/> and
/// refuses a declared index whose fingerprint matches a stored one with a different identity.
/// </para>
/// <para>
/// <b>One writing release at a time (stages 1 and 2).</b> Stop the old release before the new one applies (a
/// single process, or a Kubernetes Deployment with strategy <c>Recreate</c>); <see cref="IAsyncEntityStoreProvider.OpenAsync{T,TId}"/>
/// refuses code whose declared indexes aren't the target. As a safety net, <see cref="ApplyAsync"/> and
/// <see cref="ReconcileAsync"/> check, through the index over <c>sg</c>, for rows stamped with a generation that
/// lacks a ready index (written by a process that was still running old code) and send that index back to
/// <see cref="IndexState.Building"/> for a catch-up, with the cause in <see cref="IndexStatus.Blocker"/>.
/// </para>
/// </summary>
public interface IEntityStoreSchemaManager
{
    /// <summary>Reads the state of <paramref name="targets"/> without changing anything.</summary>
    ValueTask<IReadOnlyList<StoreStatus>> GetStatusAsync(
        IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);

    /// <summary>Lists the steps <see cref="ApplyAsync"/> and <see cref="ReconcileAsync"/> would take now, without taking them.</summary>
    ValueTask<IReadOnlyList<SchemaChange>> PlanAsync(
        IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);

    /// <summary>
    /// Expands: records the target generation, creates missing stores (recording each table's logical store and
    /// segment, and refusing a physical name another store already owns), adds the columns and database indexes of
    /// target index versions that are absent (they become <see cref="IndexState.Building"/>), backfills them in
    /// chunks, verifies a sample of ready indexes (acting per <see cref="SchemaApplyOptions.OnDrift"/>), then runs
    /// <see cref="ReconcileAsync"/>. A unique index over duplicate keys stays <see cref="IndexState.Building"/>
    /// with the duplicates in <see cref="IndexStatus.Blocker"/>. Returns the state after.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ApplyAsync(
        IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Advances what it can without changing the target: a <see cref="IndexState.Building"/> index is caught up
    /// (rows whose schema generation lacks it are recomputed) and marked <see cref="IndexState.Ready"/>; a ready
    /// index with rows stamped by a generation that lacks it goes back to <see cref="IndexState.Building"/>; an index
    /// outside the target is <see cref="IndexState.Retiring"/>, and dropped past
    /// <see cref="SchemaApplyOptions.RetainRetiredFor"/>; generation records that are not the target and that no row
    /// references are deleted. Cheap when there is nothing to do.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ReconcileAsync(
        IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Drops every <see cref="IndexState.Retiring"/> index of <paramref name="targets"/> now, ending the rollback
    /// window: the database index first, then its columns where the backend can drop them cheaply. SQLite drops the
    /// index and leaves the columns to <see cref="CompactAsync"/>.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> DropRetiredAsync(
        IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);

    /// <summary>
    /// Reclaims what dropping left behind. In SQLite it removes dropped index columns, which rewrites the table
    /// (<c>ALTER TABLE … DROP COLUMN</c> copies every row) and holds the write lock while it runs, so run it in a
    /// maintenance window. A no-op in memory.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> CompactAsync(
        IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);

    /// <summary>
    /// Resolves the duplicate keys that keep the unique <paramref name="index"/> <see cref="IndexState.Building"/>,
    /// under the migration lease, while no release serves the store. For each group of entities that share a key it
    /// calls <paramref name="resolve"/> and writes what it returns: replacements with the same ids (a new version,
    /// stamped and with the index columns filled). An entity of the group missing from the result is left as it was;
    /// a returned entity outside the group is refused. Each group commits in one transaction, only if no entity of the
    /// group changed since it was read. Writes raise no <see cref="IAsyncEntityStore{T,TId}.Changed"/> events.
    /// A replacement that collides with another key keeps the index building and is reported again in
    /// <see cref="IndexStatus.Blocker"/>; run it again. Once no duplicate is left, the index catches up and becomes
    /// <see cref="IndexState.Ready"/>. Returns the state after.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ResolveDuplicatesAsync<T, TId>(
        EntitySchema<T, TId> schema,
        EntityIndex<T> index,
        Func<IReadOnlyList<T>, IReadOnlyList<T>> resolve,
        StoreSegment segment = default,
        CancellationToken ct = default)
        where T : class, IHasId<TId>
        where TId : notnull;

    /// <summary>
    /// Recomputes the index entries of <paramref name="sampleSize"/> rows per index of <paramref name="target"/>
    /// (sampled by seeking from random ids, never by a full scan) and compares them with the stored columns.
    /// </summary>
    ValueTask<IReadOnlyList<IndexVerification>> VerifyAsync(
        StoreTarget target, int sampleSize, CancellationToken ct = default);
}
