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
/// The selector cannot be compared between runs, so a changed selector must come with a higher
/// <see cref="Version"/>: opening the store then recomputes the index for every stored entity.
/// </para>
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
public abstract class EntityIndex<T>
{
    private readonly Func<T, bool>? _includeWhen;

    /// <summary>Validates and stores the parts every index has.</summary>
    /// <param name="name">The index name; see <see cref="Name"/>.</param>
    /// <param name="version">The selector version; see <see cref="Version"/>.</param>
    /// <param name="isUnique">See <see cref="IsUnique"/>.</param>
    /// <param name="keyKinds">See <see cref="KeyKinds"/>.</param>
    /// <param name="sortKinds">See <see cref="SortKinds"/>.</param>
    /// <param name="includeWhen">Leaves out entities it rejects; <see langword="null"/> includes every entity.</param>
    private protected EntityIndex(
        string name,
        int version,
        bool isUnique,
        ImmutableArray<IndexValueKind> keyKinds,
        ImmutableArray<IndexValueKind> sortKinds,
        Func<T, bool>? includeWhen)
    {
        if (!StoreNames.IsValid(name, 32))
            throw new ArgumentException(
                $"Index name '{name}' must be 1-32 characters of lower-case letters, digits and '_', starting with a letter.",
                nameof(name));
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);

        Name = name;
        Version = version;
        IsUnique = isUnique;
        KeyKinds = keyKinds;
        SortKinds = sortKinds;
        _includeWhen = includeWhen;
    }

    /// <summary>The index name, unique within its schema. It names the backend's columns and index.</summary>
    public string Name { get; }

    /// <summary>The selector version. Raise it whenever the selectors or the filter change meaning.</summary>
    public int Version { get; }

    /// <summary>
    /// Whether no two included entities may share a key (key and sort key together, for an ordered index).
    /// Enforced by the backend; a write that would break it fails with <see cref="UniqueIndexViolationProblem"/>.
    /// </summary>
    public bool IsUnique { get; }

    /// <summary>The column kinds of the equality key; empty for an <see cref="OrderedView{T,TSort}"/>.</summary>
    public ImmutableArray<IndexValueKind> KeyKinds { get; }

    /// <summary>The column kinds of the sort key; empty for an unordered <see cref="EntityIndex{T,TKey}"/>.</summary>
    public ImmutableArray<IndexValueKind> SortKinds { get; }

    /// <summary>Whether the index orders its entries by a sort key.</summary>
    public bool IsOrdered => SortKinds.Length > 0;

    /// <summary>Whether the index leaves out entities its filter rejects (a partial index).</summary>
    public bool IsPartial => _includeWhen is not null;

    /// <summary>
    /// Computes the entry <paramref name="entity"/> has in this index. Returns <see langword="false"/> when the
    /// index's filter leaves the entity out. Backends call this on every write.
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
