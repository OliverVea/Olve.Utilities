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
/// <b>Lock.</b> Every mutating call holds the backend's migration lease: a row (a document in MongoDB) with an
/// owner, an expiry and a fencing token that increases with every acquisition. The lease is taken and renewed in
/// short transactions (<c>BEGIN IMMEDIATE</c> in SQLite, with a busy timeout); each backfill chunk runs in its own
/// short transaction that first checks the token is still current, so a manager that lost its lease (paused past
/// the expiry) stops instead of racing the next one. Concurrent managers queue; every call is idempotent and
/// continues where the last run stopped.
/// </para>
/// <para>
/// <b>Target generation.</b> Each <see cref="ApplyAsync"/> records the index versions its schemas declare as the
/// store's target generation; the last call wins, and generations are ordered by when they were applied, not by
/// any number in the code. An index version in the target is <see cref="IndexState.Building"/> until every live
/// instance writes it and old rows are caught up, then <see cref="IndexState.Ready"/>. An index version that left
/// the target is <see cref="IndexState.Retiring"/>: still written and used by instances that declare it until a live
/// instance stops writing it, dropped after <see cref="SchemaApplyOptions.RetainRetiredFor"/>. Rolling back is applying the previous release's schemas: its
/// index versions re-enter the target and, if their columns were retained, come back with a catch-up instead of a
/// rebuild.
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
    /// Expands: records the target generation, creates missing stores, adds the columns and database indexes of
    /// declared index versions that are absent (they become <see cref="IndexState.Building"/>), backfills them in
    /// chunks, verifies a sample of ready indexes (acting per <see cref="SchemaApplyOptions.OnDrift"/>), then runs
    /// <see cref="ReconcileAsync"/>. A database index build that fails (a unique index over duplicate keys, an
    /// interrupted PostgreSQL <c>CREATE INDEX CONCURRENTLY</c> that left an invalid index) leaves the index
    /// <see cref="IndexState.Building"/> with the cause in <see cref="IndexStatus.Blocker"/>; the next call drops
    /// an invalid index and builds it again. Returns the state after.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ApplyAsync(
        IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Advances what the live instances allow: an index of the target generation that every live instance writes
    /// is caught up (rows whose schema generation lacks it are recomputed) and marked <see cref="IndexState.Ready"/>;
    /// an index outside the target is marked <see cref="IndexState.Retiring"/>; a retiring index past
    /// <see cref="SchemaApplyOptions.RetainRetiredFor"/> is dropped; expired instance registrations are removed.
    /// Cheap when there is nothing to do, so an app may call it periodically.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ReconcileAsync(
        IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Drops every <see cref="IndexState.Retiring"/> index of <paramref name="targets"/> now, ending the rollback
    /// window: the database index first, then its columns where the backend can drop them cheaply (PostgreSQL:
    /// <c>DROP INDEX CONCURRENTLY</c> then <c>DROP COLUMN</c>; MongoDB: <c>dropIndex</c> then a chunked
    /// <c>$unset</c>). SQLite drops the index and leaves the columns to <see cref="CompactAsync"/>.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> DropRetiredAsync(
        IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);

    /// <summary>
    /// Reclaims what dropping left behind: in SQLite it removes dropped index columns, which rewrites the table
    /// (<c>ALTER TABLE … DROP COLUMN</c> copies every row) and holds the write lock while it runs, so run it in a
    /// maintenance window. In PostgreSQL it reports how many of the table's 1600 column slots dropped columns still
    /// use (only a table rewrite frees them). A no-op on MongoDB and in memory.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> CompactAsync(
        IReadOnlyList<StoreTarget> targets, CancellationToken ct = default);

    /// <summary>
    /// Recomputes the index entries of <paramref name="sampleSize"/> rows per index of <paramref name="target"/>
    /// (sampled by seeking from random ids, never by a full scan) and compares them with the stored columns.
    /// </summary>
    ValueTask<IReadOnlyList<IndexVerification>> VerifyAsync(
        StoreTarget target, int sampleSize, CancellationToken ct = default);
}
