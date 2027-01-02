using System.Collections.Immutable;
using System.Runtime.CompilerServices;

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
    /// <param name="name">The index name; see <see cref="EntityIndex.Name"/>.</param>
    /// <param name="key">Selects the equality key. Pure and cheap.</param>
    /// <param name="sort">Selects the sort key. Pure and cheap.</param>
    /// <param name="keyCodec">Encodes the equality key; <see langword="null"/> uses the built-in default.</param>
    /// <param name="sortCodec">Encodes the sort key; <see langword="null"/> uses the built-in default.</param>
    /// <param name="unique">
    /// Whether key and sort key together are unique (e.g. a run number within its pipeline).
    /// </param>
    /// <param name="includeWhen">Leaves out entities it rejects. Pure and cheap.</param>
    /// <param name="version">A manual version that pins the fingerprint; see <see cref="EntityIndex.Fingerprint"/>.</param>
    /// <param name="keyExpression">Filled in by the compiler; do not pass.</param>
    /// <param name="sortExpression">Filled in by the compiler; do not pass.</param>
    /// <param name="filterExpression">Filled in by the compiler; do not pass.</param>
    public OrderedIndex(
        string name,
        Func<T, TKey> key,
        Func<T, TSort> sort,
        IndexKeyCodec<TKey>? keyCodec = null,
        IndexKeyCodec<TSort>? sortCodec = null,
        bool unique = false,
        Func<T, bool>? includeWhen = null,
        int? version = null,
        [CallerArgumentExpression(nameof(key))] string keyExpression = "",
        [CallerArgumentExpression(nameof(sort))] string sortExpression = "",
        [CallerArgumentExpression(nameof(includeWhen))] string? filterExpression = null)
        : base(name, version, unique, (keyCodec ?? IndexKeyCodec<TKey>.Default).Kinds,
            IndexKeyCodecs.SortCodecOrDefault(sortCodec, name).Kinds, (keyCodec ?? IndexKeyCodec<TKey>.Default).Identity,
            IndexKeyCodecs.SortCodecOrDefault(sortCodec, name).Identity, includeWhen, keyExpression, sortExpression,
            filterExpression)
    {
        _key = key;
        _sort = sort;
        KeyCodec = keyCodec ?? IndexKeyCodec<TKey>.Default;
        SortCodec = IndexKeyCodecs.SortCodecOrDefault(sortCodec, name);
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
    /// Matches the entities whose key is any of <paramref name="keys"/> (duplicates removed, at most
    /// <see cref="EntityQuery{T}.MaxOrderedKeys"/>), merged in (sort key, id) order. Backends read one index range
    /// per key and merge them, so each chunk reads up to keys × chunk-size rows: keep the set small.
    /// </summary>
    public OrderedQuery<T, TSort> In(params ReadOnlySpan<TKey> keys) =>
        new(new EntityQuery<T>(this, EntityIndex<T, TKey>.EncodeAll(KeyCodec, keys, EntityQuery<T>.MaxOrderedKeys)), SortCodec);

    /// <inheritdoc />
    private protected override bool TryCompute(T entity, out IndexKey key, out IndexKey sort)
    {
        var keyValue = _key(entity);
        var sortValue = _sort(entity);
        if (keyValue is null || sortValue is null)
        {
            key = default;
            sort = default;
            return false;
        }

        key = KeyCodec.Encode(keyValue);
        sort = SortCodec.Encode(sortValue);
        return true;
    }
}
