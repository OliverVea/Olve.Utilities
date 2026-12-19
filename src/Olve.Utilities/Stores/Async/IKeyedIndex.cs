using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Olve.Utilities.Stores.Async;

/// <summary>An index whose keys can be listed with <see cref="IAsyncEntityStore{T,TId}.DistinctKeysAsync{TKey}"/>.</summary>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TKey">The typed key.</typeparam>
public interface IKeyedIndex<T, TKey>
{
    /// <summary>The index.</summary>
    EntityIndex<T> Definition { get; }

    /// <summary>Encodes and decodes the index's key.</summary>
    IndexKeyCodec<TKey> KeyCodec { get; }
}
