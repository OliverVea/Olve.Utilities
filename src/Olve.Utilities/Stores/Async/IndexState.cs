namespace Olve.Utilities.Stores.Async;

/// <summary>Where one index version (<see cref="EntityIndex.ColumnPrefix"/>) is in its life in one store.</summary>
public enum IndexState : byte
{
    /// <summary>
    /// Its columns do not exist. A store whose code declares it does not open (or waits, per
    /// <see cref="StoreOpenOptions.WhenAbsent"/>).
    /// </summary>
    Absent,

    /// <summary>
    /// It is in the target generation and its columns exist, so stores that declare it write them, but some rows
    /// may still lack values: the backfill, the catch-up after the last instance not writing it has gone, or the
    /// database index build has not finished. Queries on it fail with <see cref="IndexNotReadyException"/>; writes
    /// that set a key in it, if it is unique, fail with <see cref="IndexNotReadyProblem"/>.
    /// </summary>
    Building,

    /// <summary>
    /// It is in the target generation, every row has its values, every live instance writes it and its database
    /// index is valid. Queries use it.
    /// </summary>
    Ready,

    /// <summary>
    /// It left the target generation (a later <see cref="IEntityStoreSchemaManager.ApplyAsync"/> did not declare
    /// it), which starts the <see cref="SchemaApplyOptions.RetainRetiredFor"/> clock. While every live instance
    /// still writes it, its values stay correct and instances that declare it keep using it as if
    /// <see cref="Ready"/>: queries answer, a unique index enforces. From the first heartbeat at which a live
    /// instance does not write it, those instances treat it as not ready: queries fail with
    /// <see cref="IndexNotReadyException"/> and writes setting a unique key in it fail with
    /// <see cref="IndexNotReadyProblem"/>. They keep writing it either way, so a rollback inside the grace period
    /// needs only a catch-up. After the grace period its columns are dropped.
    /// </summary>
    Retiring,
}
