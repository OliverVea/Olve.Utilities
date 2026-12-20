using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A write would give two entities the same key in a unique index. Mapped from the database's unique constraint by
/// its name (<see cref="StoreNaming.IndexName"/>), so <see cref="IndexName"/> says which index fired. A primary-key
/// collision is not this: <see cref="IAsyncEntityStore{T,TId}.AddAsync"/> reports it as
/// <see cref="EntityExistsProblem"/>, and an insert race inside <see cref="IAsyncEntityStore{T,TId}.SetAsync"/> is
/// retried as an update.
/// </summary>
public sealed class UniqueIndexViolationProblem : ResultProblem
{
    /// <summary>Creates the problem for <paramref name="indexName"/> in <paramref name="storeName"/>.</summary>
    public UniqueIndexViolationProblem(string storeName, string indexName)
        : base("Another entity in store '{0}' already has this key in unique index '{1}'.", storeName, indexName)
    {
        StoreName = storeName;
        IndexName = indexName;
    }

    /// <summary>The store.</summary>
    public string StoreName { get; }

    /// <summary>The unique index whose key is taken.</summary>
    public string IndexName { get; }
}
