using System.Collections.Immutable;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An index declared in an <see cref="EntitySchema{T,TId}"/>: the only way to query an
/// <see cref="IAsyncEntityStore{T,TId}"/> other than by id.
/// <para>
/// Its key (and, for ordered indexes, its sort key) is computed in C# from the entity on every write and stored
/// next to the JSON as real columns (fields in MongoDB), each with a database index. The selector is the single
/// source of truth on every backend: no JSON paths, no expression trees, nothing that has to agree with the
/// serializer's naming policy.
/// </para>
/// <para>
/// The store only reads and writes these columns. Creating them, backfilling them and dropping them is the
/// backend's <see cref="IEntityStoreSchemaManager"/>'s job.
/// </para>
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
public abstract class EntityIndex<T> : EntityIndex
{
    private readonly Func<T, bool>? _includeWhen;

    private protected EntityIndex(
        string name,
        int? manualVersion,
        bool isUnique,
        ImmutableArray<IndexValueKind> keyKinds,
        ImmutableArray<IndexValueKind> sortKinds,
        Func<T, bool>? includeWhen,
        string keyExpression,
        string? sortExpression,
        string? filterExpression)
        : base(name, manualVersion, isUnique, keyKinds, sortKinds, includeWhen is not null,
            keyExpression, sortExpression, includeWhen is null ? null : filterExpression)
    {
        _includeWhen = includeWhen;
    }

    /// <summary>
    /// Computes the entry <paramref name="entity"/> has in this index. Returns <see langword="false"/> when the
    /// index's filter leaves the entity out. Stores call this on every write; schema managers on backfill and
    /// verification.
    /// </summary>
    public bool TryGetEntry(T entity, out IndexKey key, out IndexKey sort)
    {
        if (_includeWhen is not null && !_includeWhen(entity))
        {
            key = default;
            sort = default;
            return false;
        }

        (key, sort) = Compute(entity);
        return true;
    }

    /// <summary>Encodes the key and sort key of an entity the filter included.</summary>
    private protected abstract (IndexKey Key, IndexKey Sort) Compute(T entity);
}
