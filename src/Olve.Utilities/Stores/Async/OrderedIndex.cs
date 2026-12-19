using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An ordered index with an equality prefix: the entities with a key, ordered by a sort key, optionally within a
/// range of it (e.g. runs of a pipeline by number, newest first; failing previews of a pipeline by pull request).
/// Ties on the sort key are broken by id, so paging and streaming are stable.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TKey">The typed equality key.</typeparam>
/// <typeparam name="TSort">The typed sort key.</typeparam>
public sealed class OrderedIndex<T, TKey, TSort> : EntityIndex<T>, IKeyedIndex<T, TKey>
{
    private readonly Func<T, TKey> _key;
    private readonly Func<T, TSort> _sort;

    /// <summary>Declares an ordered index with an equality prefix.</summary>
    /// <param name="name">The index name; see <see cref="EntityIndex{T}.Name"/>.</param>
    /// <param name="key">Selects the equality key. Pure and cheap.</param>
    /// <param name="keyCodec">Encodes the equality key.</param>
    /// <param name="sort">Selects the sort key. Pure and cheap.</param>
    /// <param name="sortCodec">Encodes the sort key.</param>
    /// <param name="version">The selector version; see <see cref="EntityIndex{T}.Version"/>.</param>
    /// <param name="unique">
    /// Whether key and sort key together are unique (e.g. a run number within its pipeline).
    /// </param>
    /// <param name="includeWhen">Leaves out entities it rejects. Pure and cheap.</param>
    public OrderedIndex(
        string name,
        Func<T, TKey> key,
        IndexKeyCodec<TKey> keyCodec,
        Func<T, TSort> sort,
        IndexKeyCodec<TSort> sortCodec,
        int version = 1,
        bool unique = false,
        Func<T, bool>? includeWhen = null)
        : base(name, version, unique, keyCodec.Kinds, sortCodec.Kinds, includeWhen)
    {
        _key = key;
        _sort = sort;
        KeyCodec = keyCodec;
        SortCodec = sortCodec;
    }

    /// <inheritdoc />
    public EntityIndex<T> Definition => this;

    /// <inheritdoc />
    public IndexKeyCodec<TKey> KeyCodec { get; }

    /// <summary>Encodes and decodes the sort key.</summary>
    public IndexKeyCodec<TSort> SortCodec { get; }

    /// <summary>Matches the entities whose key is <paramref name="key"/>, in sort-key order.</summary>
    public OrderedQuery<T, TSort> Equal(TKey key) => new(new EntityQuery<T>(this, [KeyCodec.Encode(key)]), SortCodec);

    /// <summary>
    /// Matches the entities whose key is any of <paramref name="keys"/>, merged in sort-key order. Each extra key
    /// is another index range for the backend to merge, so keep the set small.
    /// </summary>
    public OrderedQuery<T, TSort> In(params ReadOnlySpan<TKey> keys) =>
        new(new EntityQuery<T>(this, EntityIndex<T, TKey>.EncodeAll(KeyCodec, keys)), SortCodec);

    /// <inheritdoc />
    private protected override (IndexKey Key, IndexKey Sort) Compute(T entity) =>
        (KeyCodec.Encode(_key(entity)), SortCodec.Encode(_sort(entity)));
}
