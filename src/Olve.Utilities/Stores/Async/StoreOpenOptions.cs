namespace Olve.Utilities.Stores.Async;

/// <summary>How <see cref="IAsyncEntityStoreProvider.OpenAsync{T,TId}"/> treats a schema that is not in place yet.</summary>
public sealed record StoreOpenOptions
{
    /// <summary>What to do when the store or a declared index is <see cref="IndexState.Absent"/>.</summary>
    public AbsentIndexBehavior WhenAbsent { get; init; } = AbsentIndexBehavior.Fail;

    /// <summary>How long <see cref="AbsentIndexBehavior.Wait"/> waits.</summary>
    public TimeSpan WaitTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether to also wait (under <see cref="AbsentIndexBehavior.Wait"/>) or fail (under
    /// <see cref="AbsentIndexBehavior.Fail"/>) while a declared index is <see cref="IndexState.Building"/>. On by
    /// default: with one writing release at a time the manager runs first, so a building index at open means
    /// something blocks it (typically duplicate keys in a unique index), and the app should not start with run
    /// creation failing. The exception names the index and its blocker. Turn it off to start anyway, with queries
    /// on the index throwing and new keys in a blocked unique index refused until it is ready.
    /// </summary>
    public bool RequireReady { get; init; } = true;

    /// <summary>
    /// The deepest offset <see cref="IAsyncEntityStore{T,TId}.QueryAsync"/> accepts: an offset above it throws
    /// <see cref="ArgumentOutOfRangeException"/>, because every database backend walks the skipped rows. Use
    /// <see cref="IAsyncEntityStore{T,TId}.StreamAsync"/> to go further.
    /// </summary>
    public int MaxOffset { get; init; } = 10_000;

    /// <summary>
    /// The largest page <see cref="IAsyncEntityStore{T,TId}.QueryAsync"/> accepts: a limit above it, a limit below 1
    /// or a negative offset throws <see cref="ArgumentOutOfRangeException"/>. With <see cref="MaxOffset"/> it keeps
    /// <c>offset + limit</c> far from overflowing <see cref="int"/>, and keeps a page's memory bounded.
    /// </summary>
    public int MaxLimit { get; init; } = 1_000;

    /// <summary>
    /// The most ids or entities one batch call (<c>GetManyAsync</c>, <c>SetManyAsync</c>, <c>MutateManyAsync</c>,
    /// <c>DeleteManyAsync</c>) accepts; more throws <see cref="ArgumentOutOfRangeException"/>. A batch holds its
    /// input and results in memory, so this bounds that; use the <c>…WhereAsync</c> methods for unbounded sets.
    /// </summary>
    public int MaxBatchSize { get; init; } = 10_000;
}
