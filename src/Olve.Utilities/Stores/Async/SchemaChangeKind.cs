namespace Olve.Utilities.Stores.Async;

/// <summary>A kind of step an <see cref="IEntityStoreSchemaManager"/> takes.</summary>
public enum SchemaChangeKind : byte
{
    /// <summary>Create the table or collection and the meta records.</summary>
    CreateStore,

    /// <summary>Add an index version's columns and database index (it becomes <see cref="IndexState.Building"/>).</summary>
    AddIndex,

    /// <summary>Fill an index version's columns for existing rows.</summary>
    Backfill,

    /// <summary>Refill the rows written by instances that did not write the index, then mark it ready.</summary>
    CatchUpAndMarkReady,

    /// <summary>Mark an index version the target generation no longer declares as retiring.</summary>
    Retire,

    /// <summary>Drop a retired index version's columns and database index.</summary>
    DropIndex,

    /// <summary>Rebuild an index version whose sampled verification found stored values that differ from the selector.</summary>
    Rebuild,
}
