namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Owns a backend's storage layout, which stores only use: it creates tables or collections, tracks every index
/// version in a meta table, adds index columns, backfills them, marks them ready, verifies them against the
/// selectors and drops the ones no live instance declares. Each backend provides one next to its
/// <see cref="IAsyncEntityStoreProvider"/>.
/// <para>
/// It runs inside the app's own binary, because backfill and verification need the app's selectors: at startup
/// before the stores open, as a migrate command of the app's CLI, or as a pipeline step that runs that command
/// before a deploy. Every mutating call takes the backend's migration lock (a PostgreSQL advisory lock, a MongoDB
/// lock document with a lease, a SQLite write transaction), so concurrent managers queue instead of racing, and
/// every call is idempotent: run it again and it continues where the last run stopped.
/// </para>
/// <para>
/// An index becomes ready in two steps, because instances running older code may still write rows without it
/// (see the design doc, "Multiple instances"): <see cref="ApplyAsync"/> adds and backfills, and
/// <see cref="ReconcileAsync"/>, once every live instance writes the index, refills the rows older instances wrote
/// and marks it ready. A single-instance app calls both at startup and is done.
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
    /// Expands: creates missing stores, adds the columns of declared index versions that are absent (they become
    /// <see cref="IndexState.Building"/>), backfills them in chunks, verifies a sample of ready indexes (acting per
    /// <see cref="SchemaApplyOptions.OnDrift"/>), then runs <see cref="ReconcileAsync"/>. Returns the state after.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ApplyAsync(
        IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Advances what the live instances allow: an index every live instance writes is caught up (rows whose schema
    /// generation lacks it are recomputed) and marked <see cref="IndexState.Ready"/>; an index some live instance
    /// no longer declares is marked <see cref="IndexState.Retiring"/>; a retiring index no live instance declares
    /// is dropped. Cheap when there is nothing to do, so an app may call it periodically.
    /// </summary>
    ValueTask<IReadOnlyList<StoreStatus>> ReconcileAsync(
        IReadOnlyList<StoreTarget> targets, SchemaApplyOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Recomputes the index entries of <paramref name="sampleSize"/> rows per index of <paramref name="target"/>
    /// (sampled by seeking from random ids, never by a full scan) and compares them with the stored columns.
    /// </summary>
    ValueTask<IReadOnlyList<IndexVerification>> VerifyAsync(
        StoreTarget target, int sampleSize, CancellationToken ct = default);
}
