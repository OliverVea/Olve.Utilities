namespace Olve.Utilities.Stores.Async;

/// <summary>How an <see cref="IEntityStoreSchemaManager"/> applies schemas.</summary>
public sealed record SchemaApplyOptions
{
    /// <summary>
    /// Rows read and written per backfill or catch-up chunk, each in its own short transaction. Every row write is
    /// conditional on the version read, so a chunk never overwrites a concurrent write.
    /// </summary>
    public int ChunkSize { get; init; } = 1000;

    /// <summary>
    /// Rows sampled per ready index to check stored values against the selector; 0 skips verification. A check,
    /// not a guarantee: drift in a fraction <c>p</c> of rows is found with probability <c>1-(1-p)^n</c>.
    /// </summary>
    public int VerifySampleSize { get; init; } = 100;

    /// <summary>What to do when verification finds a mismatch.</summary>
    public DriftAction OnDrift { get; init; } = DriftAction.Fail;

    /// <summary>
    /// How long a <see cref="IndexState.Retiring"/> index keeps its columns before the manager drops it. The grace period is the rollback window: running the previous
    /// release's schemas through <see cref="IEntityStoreSchemaManager.ApplyAsync"/> inside it brings the index back
    /// with a catch-up instead of a full rebuild. <see cref="Timeout.InfiniteTimeSpan"/> never drops;
    /// <see cref="IEntityStoreSchemaManager.DropRetiredAsync"/> drops at once.
    /// </summary>
    public TimeSpan RetainRetiredFor { get; init; } = TimeSpan.FromDays(7);

    /// <summary>
    /// Whether <see cref="IEntityStoreSchemaManager.ApplyAsync"/> keeps reconciling until every index of the target
    /// generation is <see cref="IndexState.Ready"/>, or returns after one pass. With one writing release at a time
    /// one pass finishes everything a pass can; waiting only helps while another manager (a migrate job) is still
    /// backfilling. A blocked unique index never becomes ready by waiting.
    /// </summary>
    public bool WaitForReady { get; init; }

    /// <summary>How long <see cref="WaitForReady"/> waits before returning the state as it is.</summary>
    public TimeSpan WaitTimeout { get; init; } = TimeSpan.FromMinutes(10);
}
