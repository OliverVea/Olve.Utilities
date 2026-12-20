namespace Olve.Utilities.Stores.Async;

/// <summary>One index version's state in one store, as an <see cref="IEntityStoreSchemaManager"/> reports it.</summary>
/// <param name="Index">The index name.</param>
/// <param name="Fingerprint">The index version (<see cref="EntityIndex.Fingerprint"/>).</param>
/// <param name="State">Where it is in its life.</param>
/// <param name="Declared">Whether the schemas given to the manager declare this version.</param>
/// <param name="LiveInstancesWriting">How many live instances write it.</param>
/// <param name="LiveInstances">How many instances of the store are live.</param>
/// <param name="Blocker">
/// Why it is not <see cref="IndexState.Ready"/> yet, in words (e.g. "1 live instance does not write it",
/// "backfill 40% done", "duplicate key (p1, 7) in unique index"), or <see langword="null"/>.
/// </param>
public sealed record IndexStatus(
    string Index,
    string Fingerprint,
    IndexState State,
    bool Declared,
    int LiveInstancesWriting,
    int LiveInstances,
    string? Blocker);
