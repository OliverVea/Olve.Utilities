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
    /// <see cref="AbsentIndexBehavior.Fail"/>) while a declared index is <see cref="IndexState.Building"/>. Off by
    /// default: during a rolling deploy an index only becomes ready after the new instances are up and writing it,
    /// so requiring ready at open would deadlock. Turn it on for a single instance whose manager ran first.
    /// </summary>
    public bool RequireReady { get; init; }

    /// <summary>
    /// The deepest offset <see cref="IAsyncEntityStore{T,TId}.QueryAsync"/> accepts; deeper ones throw
    /// <see cref="ArgumentOutOfRangeException"/>, because every database backend walks the skipped rows.
    /// </summary>
    public int MaxOffset { get; init; } = 10_000;
}
