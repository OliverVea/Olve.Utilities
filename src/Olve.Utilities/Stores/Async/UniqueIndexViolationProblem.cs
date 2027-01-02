using Olve.Results;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// A write would give two entities the same key in a unique index. Mapped from the database's error to the index
/// whose constraint fired, so <see cref="IndexName"/> says which one: SQLite reports extended code
/// <c>SQLITE_CONSTRAINT_UNIQUE</c> (2067) with the columns (<c>table.ix_&lt;index&gt;_&lt;fp&gt;_k0, …</c>), which map
/// back through <see cref="EntityIndex.ColumnPrefix"/>; other backends map their constraint or index name through
/// <see cref="StoreNaming.IndexName"/>. A primary-key collision is not this (SQLite:
/// <c>SQLITE_CONSTRAINT_PRIMARYKEY</c>, 1555): <see cref="IAsyncEntityStore{T,TId}.AddAsync"/> reports it as
/// <see cref="EntityExistsProblem"/>, and inside <see cref="IAsyncEntityStore{T,TId}.SetAsync"/> it means another
/// writer inserted first, so the write is retried.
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
