using System.Collections.Immutable;
using Olve.Utilities.Ids;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Turns a typed key (an id, an index key or a sort key) into the <see cref="IndexValue"/> columns every backend
/// stores, and back. Explicit, so ids and keys need no reflection: the built-ins are in
/// <see cref="IndexKeyCodecs"/>, and an app writes its own for a custom key type.
/// </summary>
/// <typeparam name="TKey">The typed key.</typeparam>
public abstract class IndexKeyCodec<TKey>
{
    /// <summary>The kind of each column, in order. Fixed per codec: it decides the backend's column types.</summary>
    public abstract ImmutableArray<IndexValueKind> Kinds { get; }

    /// <summary>Encodes <paramref name="key"/>, one value per column of <see cref="Kinds"/>.</summary>
    public abstract IndexKey Encode(TKey key);

    /// <summary>Decodes a key that <see cref="Encode"/> produced.</summary>
    public abstract TKey Decode(IndexKey key);
}
