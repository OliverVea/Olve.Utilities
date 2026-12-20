using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An equality index: find the entities with a given key, or any of a set of keys (e.g. runs by pipeline, previews
/// by state). Matches come in id order.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TKey">The typed key.</typeparam>
public sealed class EntityIndex<T, TKey> : EntityIndex<T>, IKeyedIndex<T, TKey>
{
    private readonly Func<T, TKey> _key;

    /// <summary>Declares an equality index.</summary>
    /// <param name="name">The index name; see <see cref="EntityIndex.Name"/>.</param>
    /// <param name="key">Selects the key. Pure and cheap: it runs on every write.</param>
    /// <param name="keyCodec">
    /// Encodes the key; <see langword="null"/> uses <see cref="IndexKeyCodec{TKey}.Default"/>, which covers the
    /// built-in key types.
    /// </param>
    /// <param name="unique">Whether keys are unique; see <see cref="EntityIndex.IsUnique"/>.</param>
    /// <param name="includeWhen">
    /// Leaves out entities it rejects, so the index holds only what is worth finding (e.g. only active attempts).
    /// Pure and cheap.
    /// </param>
    /// <param name="version">
    /// A manual version that pins the fingerprint; <see langword="null"/> (the default) derives it from the
    /// selector source. See <see cref="EntityIndex.Fingerprint"/>.
    /// </param>
    /// <param name="keyExpression">Filled in by the compiler; do not pass.</param>
    /// <param name="filterExpression">Filled in by the compiler; do not pass.</param>
    public EntityIndex(
        string name,
        Func<T, TKey> key,
        IndexKeyCodec<TKey>? keyCodec = null,
        bool unique = false,
        Func<T, bool>? includeWhen = null,
        int? version = null,
        [CallerArgumentExpression(nameof(key))] string keyExpression = "",
        [CallerArgumentExpression(nameof(includeWhen))] string? filterExpression = null)
        : base(name, version, unique, (keyCodec ?? IndexKeyCodec<TKey>.Default).Kinds, [],
            (keyCodec ?? IndexKeyCodec<TKey>.Default).Identity, null, includeWhen, keyExpression, null, filterExpression)
    {
        _key = key;
        KeyCodec = keyCodec ?? IndexKeyCodec<TKey>.Default;
    }

    /// <inheritdoc />
    public EntityIndex<T> Definition => this;

    /// <inheritdoc />
    public IndexKeyCodec<TKey> KeyCodec { get; }

    /// <summary>Matches the entities whose key is <paramref name="key"/>.</summary>
    public EntityQuery<T> Equal(TKey key) => new(this, [KeyCodec.Encode(key)]);

    /// <summary>
    /// Matches the entities whose key is any of <paramref name="keys"/> (duplicates removed, at most
    /// <see cref="EntityQuery{T}.MaxKeys"/>), in (key, id) order: grouped by key, so the backend reads the index in
    /// order and never sorts.
    /// </summary>
    public EntityQuery<T> In(params ReadOnlySpan<TKey> keys) => new(this, EncodeAll(KeyCodec, keys, EntityQuery<T>.MaxKeys));

    /// <inheritdoc />
    private protected override bool TryCompute(T entity, out IndexKey key, out IndexKey sort)
    {
        sort = IndexKey.Empty;
        var value = _key(entity);
        if (value is null)
        {
            key = default;
            return false;
        }

        key = KeyCodec.Encode(value);
        return true;
    }

    // Encodes, removes duplicates (by encoded value, keeping the first), then enforces the cap on what is left.
    internal static ImmutableArray<IndexKey> EncodeAll<TAny>(
        IndexKeyCodec<TAny> codec, ReadOnlySpan<TAny> keys, int maxKeys)
    {
        if (keys.IsEmpty) throw new ArgumentException("At least one key is required.", nameof(keys));

        var seen = new HashSet<IndexKey>();
        var builder = ImmutableArray.CreateBuilder<IndexKey>(keys.Length);
        foreach (var key in keys)
        {
            var encoded = codec.Encode(key);
            if (seen.Add(encoded)) builder.Add(encoded);
        }

        if (builder.Count > maxKeys)
            throw new ArgumentOutOfRangeException(
                nameof(keys), builder.Count,
                $"At most {maxKeys} distinct keys per query on this index, got {builder.Count}: split the set, or index a coarser key.");

        return builder.ToImmutable();
    }
}
