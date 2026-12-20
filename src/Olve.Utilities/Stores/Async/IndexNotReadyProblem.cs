using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A write was refused because it sets a new key in a unique index that can't enforce uniqueness yet: one that is
/// <see cref="IndexState.Building"/>, whose constraint can't see the keys of rows not yet backfilled, so the write
/// could create a duplicate the index would never report. Nothing was written. The write succeeds once the index is
/// ready. Until then, writes that keep the entity's key in the index (they leave its columns as they are, for the
/// catch-up to fill) or leave the entity out of it still go through.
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
