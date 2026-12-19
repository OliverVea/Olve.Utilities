using System.Collections.Immutable;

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
    /// <param name="name">The index name; see <see cref="EntityIndex{T}.Name"/>.</param>
    /// <param name="key">Selects the key. Pure and cheap: it runs on every write.</param>
    /// <param name="keyCodec">Encodes the key.</param>
    /// <param name="version">The selector version; see <see cref="EntityIndex{T}.Version"/>.</param>
    /// <param name="unique">Whether keys are unique; see <see cref="EntityIndex{T}.IsUnique"/>.</param>
    /// <param name="includeWhen">
    /// Leaves out entities it rejects, so the index holds only what is worth finding (e.g. only active attempts).
    /// Pure and cheap.
    /// </param>
    public EntityIndex(
        string name,
        Func<T, TKey> key,
        IndexKeyCodec<TKey> keyCodec,
        int version = 1,
        bool unique = false,
        Func<T, bool>? includeWhen = null)
        : base(name, version, unique, keyCodec.Kinds, [], includeWhen)
    {
        _key = key;
        KeyCodec = keyCodec;
    }

    /// <inheritdoc />
    public EntityIndex<T> Definition => this;

    /// <inheritdoc />
    public IndexKeyCodec<TKey> KeyCodec { get; }

    /// <summary>Matches the entities whose key is <paramref name="key"/>.</summary>
    public EntityQuery<T> Equal(TKey key) => new(this, [KeyCodec.Encode(key)]);

    /// <summary>Matches the entities whose key is any of <paramref name="keys"/>.</summary>
    public EntityQuery<T> In(params ReadOnlySpan<TKey> keys) => new(this, EncodeAll(KeyCodec, keys));

    /// <inheritdoc />
    private protected override (IndexKey Key, IndexKey Sort) Compute(T entity) =>
        (KeyCodec.Encode(_key(entity)), IndexKey.Empty);

    internal static ImmutableArray<IndexKey> EncodeAll<TAny>(IndexKeyCodec<TAny> codec, ReadOnlySpan<TAny> keys)
    {
        if (keys.IsEmpty) throw new ArgumentException("At least one key is required.", nameof(keys));

        var builder = ImmutableArray.CreateBuilder<IndexKey>(keys.Length);
        foreach (var key in keys) builder.Add(codec.Encode(key));
        return builder.MoveToImmutable();
    }
}
