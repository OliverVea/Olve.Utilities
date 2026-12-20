namespace Olve.Utilities.Stores.Async;

/// <summary>How an <see cref="IEntityStoreSchemaManager"/> applies schemas.</summary>
public sealed record SchemaApplyOptions
{
    /// <summary>Rows read and written per backfill or catch-up chunk, each in its own transaction.</summary>
    public int ChunkSize { get; init; } = 1000;

    /// <summary>Rows sampled per ready index to check stored values against the selector; 0 skips verification.</summary>
    public int VerifySampleSize { get; init; } = 100;

    /// <summary>What to do when verification finds a mismatch.</summary>
    public DriftAction OnDrift { get; init; } = DriftAction.Fail;

    /// <summary>
    /// Whether to drop index versions no live instance declares. Off, they stay <see cref="IndexState.Retiring"/>
    /// until a later run drops them.
    /// </summary>
    public bool DropRetired { get; init; } = true;
}
