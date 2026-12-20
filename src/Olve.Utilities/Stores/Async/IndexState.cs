namespace Olve.Utilities.Stores.Async;

/// <summary>Where one index version (<see cref="EntityIndex.StorageName"/>) is in its life in one store.</summary>
public enum IndexState : byte
{
    /// <summary>
    /// Its columns do not exist. A store whose code declares it does not open (or waits, per
    /// <see cref="StoreOpenOptions.WhenAbsent"/>).
    /// </summary>
    Absent,

    /// <summary>
    /// Its columns exist and stores that declare it write them, but some rows may still lack values: the backfill,
    /// or the catch-up after the last instance not writing it has gone, has not finished. Queries on it fail with
    /// <see cref="IndexNotReadyException"/>.
    /// </summary>
    Building,

    /// <summary>Every row has its values and every live instance writes it. Queries use it.</summary>
    Ready,

    /// <summary>
    /// A live instance no longer declares it, so its columns go stale. Queries on it fail with
    /// <see cref="IndexNotReadyException"/>; once no live instance declares it, the manager drops it.
    /// </summary>
    Retiring,
}
