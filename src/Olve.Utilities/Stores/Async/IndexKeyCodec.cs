using System.Collections.Immutable;
using Olve.Utilities.Ids;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// Turns a typed key (an id, an index key or a sort key) into the <see cref="IndexValue"/> columns every backend
/// stores, and back, without reflection. Built-in key types need none passed: <see cref="Default"/> finds theirs.
/// An app passes its own codec for a custom key type, or registers it once with
/// <see cref="IndexKeyCodecs.Register{TKey}"/>.
/// </summary>
/// <typeparam name="TKey">The typed key.</typeparam>
public abstract class IndexKeyCodec<TKey>
{
    /// <summary>The kind of each column, in order. Fixed per codec: it decides the backend's column types.</summary>
    public abstract ImmutableArray<IndexValueKind> Kinds { get; }

    /// <summary>
    /// Names what this codec stores, e.g. <c>int64</c> or <c>enum-name:MyApp.RunStatus(Running,Done)</c>. It is part
    /// of every index fingerprint, so a codec that starts storing keys differently must change its identity: the
    /// index then gets new columns and a backfill instead of a silent mix of old and new encodings. Built-in enum
    /// codecs include the member names, so adding, removing or renaming a member rebuilds the indexes on it.
    /// </summary>
    public abstract string Identity { get; }

    /// <summary>Encodes <paramref name="key"/>, one value per column of <see cref="Kinds"/>.</summary>
    /// <exception cref="ArgumentException">The key can't be indexed: it is null, or a NaN double.</exception>
    public abstract IndexKey Encode(TKey key);

    /// <summary>Decodes a key that <see cref="Encode"/> produced.</summary>
    public abstract TKey Decode(IndexKey key);

    /// <summary>
    /// The codec used when an index or schema is declared without one. Resolved once per key type, without
    /// reflection over members: a codec registered with <see cref="IndexKeyCodecs.Register{TKey}"/> first, then the
    /// built-ins: <see cref="string"/>, <see cref="bool"/>, <see cref="System.Guid"/>, <see cref="byte"/>,
    /// <see cref="short"/>, <see cref="int"/>, <see cref="long"/>, <see cref="uint"/>, <see cref="float"/>,
    /// <see cref="double"/>, <see cref="System.DateTimeOffset"/>, <see cref="System.DateTime"/>, <see cref="Ids.Id"/>,
    /// <see cref="Ids.Id{T}"/>, <see cref="Ids.ShortId{T}"/>, enums, and <see cref="Nullable{T}"/> of each of these
    /// value types (a null key is never indexed; encoding one throws). Tuples of these are registered by the Stores source generator for each
    /// tuple an index declares (see the design doc), or by hand with
    /// <see cref="IndexKeyCodecs.Composite{T1,T2}()"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">No codec is registered or built in for <typeparamref name="TKey"/>.</exception>
    public static IndexKeyCodec<TKey> Default =>
        IndexKeyCodecs.Registered<TKey>.Codec ?? IndexKeyCodecs.BuiltIn<TKey>.Codec ??
        throw new NotSupportedException(
            $"No index key codec for '{typeof(TKey)}'. Pass one, or register it with IndexKeyCodecs.Register.");
}
