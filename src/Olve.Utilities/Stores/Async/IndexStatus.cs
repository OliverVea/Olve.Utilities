namespace Olve.Utilities.Stores.Async;

/// <summary>
/// One index version's state in one store, as an <see cref="IEntityStoreSchemaManager"/> reports it. Backends with
/// an instance registry (stages 3 and 4) add their details as init-only properties, which doesn't break this shape.
/// </summary>
/// <param name="Index">The index name.</param>
/// <param name="Fingerprint">The index version (<see cref="EntityIndex.Fingerprint"/>).</param>
/// <param name="State">Where it is in its life.</param>
/// <param name="Declared">Whether this version is in the store's target generation (the last applied schemas).</param>
/// <param name="RetiredAt">When it left the target generation, for a <see cref="IndexState.Retiring"/> index.</param>
/// <param name="Blocker">
/// Why it is not <see cref="IndexState.Ready"/> yet, in words (e.g. "backfill 40% done",
/// "duplicate key (p1, 7) in unique index", "1,204 rows written by a generation without it"), or <see langword="null"/>.
/// </param>
public sealed record IndexStatus(
    string Index,
    string Fingerprint,
    IndexState State,
    bool Declared,
    DateTimeOffset? RetiredAt,
    string? Blocker);
