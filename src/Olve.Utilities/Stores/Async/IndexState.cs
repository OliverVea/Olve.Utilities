namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Where one index version (<see cref="EntityIndex.ColumnPrefix"/>) is in its life in one store. Backends without
/// an instance registry (in-memory and SQLite, stages 1 and 2) assume one writing release at a time; the extra
/// rules for several live instances belong to the backends that add a registry and don't change these states.
/// </summary>
public enum IndexState : byte
{
    /// <summary>
    /// Its columns do not exist. A store whose code declares it does not open (or waits, per
    /// <see cref="StoreOpenOptions.WhenAbsent"/>).
    /// </summary>
    Absent,

    /// <summary>
    /// It is in the target generation and its columns exist, so stores that declare it write them, but some rows
    /// may still lack values: the backfill or the catch-up has not finished, the database index build has not
    /// finished, or existing rows hold duplicate keys of a unique index (listed in <see cref="IndexStatus.Blocker"/>).
    /// Queries on it fail with <see cref="IndexNotReadyException"/>. If it is unique, writes that set a new key in
    /// it fail with <see cref="IndexNotReadyProblem"/>, and writes that keep the entity's key leave its columns
    /// untouched for the catch-up to fill.
    /// </summary>
    Building,

    /// <summary>
    /// It is in the target generation, every row has its values and its database index is built and valid. Queries
    /// use it.
    /// </summary>
    Ready,

    /// <summary>
    /// It left the target generation (a later <see cref="IEntityStoreSchemaManager.ApplyAsync"/> did not declare
    /// it). Nothing queries it: code that declares it can't open the store until its schemas are applied again.
    /// Its columns are kept for <see cref="SchemaApplyOptions.RetainRetiredFor"/>, the rollback window, so applying
    /// the previous release's schemas brings it back with a catch-up instead of a rebuild; then they are dropped.
    /// </summary>
    Retiring,
}
