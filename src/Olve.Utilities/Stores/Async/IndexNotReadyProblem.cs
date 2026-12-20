using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A write was refused because it sets a key in a unique index that can't enforce uniqueness yet or any more: one
/// that is <see cref="IndexState.Building"/> (rows not backfilled yet are invisible to the database's constraint),
/// or <see cref="IndexState.Retiring"/> with a live instance that no longer writes it. The write could create a
/// duplicate the index would never report. Nothing was written. The write succeeds once the index is ready; until then
/// writes that leave the index's key unchanged (or leave the entity out of it) still go through.
/// </summary>
public sealed class IndexNotReadyProblem : ResultProblem
{
    /// <summary>Creates the problem for <paramref name="indexName"/> in <paramref name="storeName"/>.</summary>
    public IndexNotReadyProblem(string storeName, string indexName, IndexState state)
        : base("Unique index '{1}' of store '{0}' is {2}, so it can't guarantee this key is free yet.",
            storeName, indexName, state)
    {
        StoreName = storeName;
        IndexName = indexName;
        State = state;
    }

    /// <summary>The store.</summary>
    public string StoreName { get; }

    /// <summary>The unique index that is not ready.</summary>
    public string IndexName { get; }

    /// <summary>Its state when the write was refused.</summary>
    public IndexState State { get; }
}
